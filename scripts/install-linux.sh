#!/usr/bin/env bash
# Installs (or updates) Bebop as a desktop app for the current Linux user.
#
#   scripts/install-linux.sh              install or update
#   scripts/install-linux.sh --uninstall  remove the app (your data stays)
#
# What it sets up, all under your home folder and without sudo:
#   ~/.local/lib/bebop/                       the published app
#   ~/.config/systemd/user/bebop.service      starts it when you log in, restarts it if it dies
#   ~/.local/bin/bebop                        opens it in its own window (Brave/Chrome/Chromium --app)
#   ~/.local/bin/bebop-admin                  accounts: list, create, set a password
#   ~/.local/share/applications/bebop.desktop the icon in your app menu (and a copy on the desktop)
#
# Your data is NOT here: it stays in ~/.local/share/Bebop. Every install backs the
# database up first, because a new version may migrate it on its first start.
#
# Upgrading from "Trust Finance" (the app's old name): the old install is migrated.
#   1. the old service is stopped and its database backed up;
#   2. ~/.local/share/TrustFinance moves to ~/.local/share/Bebop — only if that does not exist;
#   3. ~/.config/trust-finance/oauth.env moves to ~/.config/bebop/oauth.env;
#   4. only once Bebop answers on /health are the old service, commands, icons and app removed.
# If anything fails before step 4, the database is restored from that backup (a newer
# version may already have migrated it), the data and keys move back and the old app
# starts again — and the script says whether it answered.
set -euo pipefail

# Overridable for a throwaway test install that must not touch the real one. Prefer
# XDG_DATA_HOME over BEBOP_DATA: the app then finds its folder on its own (Bebop, or the
# pre-rename one), exactly as in a real install.
#   XDG_DATA_HOME=/tmp/bebop-test/share BEBOP_NAME=bebop-test BEBOP_PORT=5163 \
#   BEBOP_LEGACY_NAME=tf-legacy scripts/install-linux.sh
APP_NAME="${BEBOP_NAME:-bebop}"
PORT="${BEBOP_PORT:-5062}"
URL="http://localhost:${PORT}"
DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
DATA="${BEBOP_DATA:-$DATA_HOME/Bebop}"
LEGACY_NAME="${BEBOP_LEGACY_NAME:-trust-finance}"
LEGACY_DATA="${BEBOP_LEGACY_DATA:-$DATA_HOME/TrustFinance}"
LEGACY_URL="http://localhost:${BEBOP_LEGACY_PORT:-$PORT}"

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LIB_PARENT="$HOME/.local/lib"
LIB="$LIB_PARENT/$APP_NAME"
BIN="$HOME/.local/bin"
UNIT_DIR="$HOME/.config/systemd/user"
UNIT="$UNIT_DIR/$APP_NAME.service"
APPS_DIR="$HOME/.local/share/applications"
DESKTOP="$APPS_DIR/$APP_NAME.desktop"
ICON_DIR="$HOME/.local/share/icons/hicolor/scalable/apps"
# The desktop folder in the user's language ("Área de Trabalho", "Desktop"…). When there is
# none, or it is the home folder itself, no desktop icon is made.
DESKTOP_DIR="$(xdg-user-dir DESKTOP 2>/dev/null || true)"
[[ -z "$DESKTOP_DIR" || "$DESKTOP_DIR" == "$HOME" || ! -d "$DESKTOP_DIR" ]] && DESKTOP_DIR=""
DESKTOP_ICON="${DESKTOP_DIR:+$DESKTOP_DIR/$APP_NAME.desktop}"
# Only a non-default data location needs telling; the app finds the default one itself.
# BEBOP_DATA pins the file; a custom XDG_DATA_HOME only moves the root the app searches.
DB_ENV=""; DB_EXPORT=""
if [[ -n "${BEBOP_DATA:-}" ]]; then
  DB_ENV="Environment=\"ConnectionStrings__Default=Data Source=$DATA/trustfinance.db\""
  DB_EXPORT="export ConnectionStrings__Default=\"Data Source=$DATA/trustfinance.db\""
elif [[ "$DATA_HOME" != "$HOME/.local/share" ]]; then
  DB_ENV="Environment=\"XDG_DATA_HOME=$DATA_HOME\""
  DB_EXPORT="export XDG_DATA_HOME=\"$DATA_HOME\""
fi

CONFIG_DIR="$HOME/.config/$APP_NAME"
OAUTH_ENV="$CONFIG_DIR/oauth.env"
LEGACY_OAUTH_ENV="$HOME/.config/$LEGACY_NAME/oauth.env"

say() { printf '\033[1m==>\033[0m %s\n' "$*"; }

# Removes one install's service, commands, icons, app folder and browser profiles.
# Never touches the data folder or oauth.env.
remove_install() {
  local name="$1"
  systemctl --user disable --now "$name.service" >/dev/null 2>&1 || true
  rm -f "$UNIT_DIR/$name.service" "$BIN/$name" "$BIN/$name-admin" \
        "$APPS_DIR/$name.desktop" "$ICON_DIR/$name.svg"
  [[ -n "$DESKTOP_DIR" ]] && rm -f "$DESKTOP_DIR/$name.desktop"
  rm -rf "$LIB_PARENT/$name"
  # The app's own browser profiles: they hold its session cookie, so they go too.
  local profile
  for profile in "$HOME/.config/$name/browser-profile" "$HOME"/snap/*/common/"$name-profile"; do
    if [[ -e "$profile" ]]; then rm -rf "$profile"; say "Perfil do navegador apagado: $profile"; fi
  done
  systemctl --user daemon-reload
}

if [[ "${1:-}" == "--uninstall" ]]; then
  say "Parando e removendo o serviço"
  remove_install "$APP_NAME"
  [[ -f "$OAUTH_ENV" ]] && say "As chaves do login externo continuam em $OAUTH_ENV (apague se não for reinstalar)"
  say "Removido. Seus dados continuam em $DATA"
  exit 0
fi

command -v dotnet >/dev/null || { echo "dotnet não encontrado. Instale o .NET 10 SDK." >&2; exit 1; }

# Is there an install from before the rename? (Never when testing under the same name.)
legacy_present=false
if [[ "$LEGACY_NAME" != "$APP_NAME" ]] &&
   [[ -e "$UNIT_DIR/$LEGACY_NAME.service" || -d "$LIB_PARENT/$LEGACY_NAME" ||
      -e "$BIN/$LEGACY_NAME" || -f "$LEGACY_DATA/trustfinance.db" || -f "$LEGACY_OAUTH_ENV" ]]; then
  legacy_present=true
fi

BACKUP_NAME=""   # file name of this run's backup, inside <data folder>/backups

backup_db() {   # backup_db <data folder>: a consistent copy in <folder>/backups, keeps the last 10
  local dir="$1" stamp backup
  [[ -f "$dir/trustfinance.db" ]] || return 0
  mkdir -p "$dir/backups"
  chmod 700 "$dir/backups"
  stamp="$(date +%Y%m%d-%H%M%S)"
  backup="$dir/backups/trustfinance-$stamp.db"
  if command -v sqlite3 >/dev/null; then
    sqlite3 "$dir/trustfinance.db" ".backup '$backup'"
  else
    # The service is stopped, so the WAL is checkpointed and the main file alone is consistent.
    cp -p "$dir/trustfinance.db" "$backup"
  fi
  chmod 600 "$backup"
  ls -1t "$dir/backups"/trustfinance-*.db 2>/dev/null | tail -n +11 | xargs -r rm -f
  BACKUP_NAME="$(basename "$backup")"
}

# restore_db <data folder>: puts this run's backup back once the new version has run
# against the database (its migrations are not undone by going back to the old app). The
# attempted state is kept beside the backups. The service must be stopped.
restore_db() {
  local dir="$1" failed
  [[ $started_new == true && -n "$BACKUP_NAME" && -f "$dir/backups/$BACKUP_NAME" ]] || return 0
  failed="$dir/backups/tentativa-$(date +%Y%m%d-%H%M%S).db"
  if [[ -f "$dir/trustfinance.db" ]]; then cp -p "$dir/trustfinance.db" "$failed" && chmod 600 "$failed" || true; fi
  rm -f "$dir/trustfinance.db-wal" "$dir/trustfinance.db-shm"
  cp -p "$dir/backups/$BACKUP_NAME" "$dir/trustfinance.db"
  chmod 600 "$dir/trustfinance.db"
  echo "Banco restaurado do backup $dir/backups/$BACKUP_NAME (o estado da tentativa ficou em $failed)." >&2
}

# wait_health <url> <what> <service>: waits up to 20 s and says plainly whether it came back.
wait_health() {
  local url="$1" what="$2" service="$3"
  for _ in $(seq 1 40); do
    if curl -fs -o /dev/null "$url/health"; then echo "OK: $what voltou e responde em $url." >&2; return 0; fi
    sleep 0.5
  done
  echo "ATENÇÃO: $what NÃO voltou ($url/health não responde). Veja: journalctl --user -u $service -n 50" >&2
  return 1
}

# 1. Build first, while the running version keeps serving. The staging folder sits next to
#    the install (same filesystem), so the swap below is a rename, not a copy. If the build
#    fails, set -e stops here and the trap removes the half-built folder: nothing changed.
mkdir -p "$LIB_PARENT"
staging="$(mktemp -d "$LIB_PARENT/.$APP_NAME-new.XXXXXX")"
previous=""
fresh_install=true; [[ -d "$LIB" ]] && fresh_install=false
stopped=false          # this script stopped the (new-name) service
legacy_stopped=false   # this script stopped the old-name service
moved_data=false
moved_oauth=false
aside=""               # a Bebop data folder without a database, moved aside for the migration
started_new=false      # the new version has been started against the database
done_ok=false

# On any failure: drop the half-built folder and put things back as they were — the
# previous app version, the database as it was before this run (from the backup), and,
# if the migration from the old name had started or the old app was stopped, the data,
# the keys and the old app itself. Then wait for whatever was restarted and say if it is up.
cleanup() {
  local status=$?
  [[ -n "$staging" ]] && rm -rf "$staging"
  [[ $status -eq 0 || $done_ok == true ]] && return
  set +e
  systemctl --user stop "$APP_NAME.service" 2>/dev/null
  if [[ -n "$previous" ]]; then
    mv -T --exchange "$previous" "$LIB" && rm -rf "$previous"
    previous=""
    echo "Versão anterior do Bebop recolocada em $LIB." >&2
    fresh_install=false
  fi
  restore_db "$DATA"
  if [[ $moved_data == true || $moved_oauth == true || $legacy_stopped == true ]]; then
    echo "A migração não terminou — devolvendo tudo para o app antigo ($LEGACY_NAME)." >&2
    # Bebop must not start next to the old app (same port, and at login): a fresh install
    # goes away entirely, an existing one is disabled.
    if [[ $fresh_install == true ]]; then remove_install "$APP_NAME"; else systemctl --user disable --now "$APP_NAME.service" >/dev/null 2>&1; fi
    if [[ $moved_data == true ]]; then
      mv -T "$DATA" "$LEGACY_DATA" || echo "ATENÇÃO: mova $DATA de volta para $LEGACY_DATA à mão." >&2
      if [[ -n "$aside" ]]; then mv -T "$aside" "$DATA" || echo "ATENÇÃO: $aside era $DATA; mova de volta." >&2; fi
    fi
    if [[ $moved_oauth == true ]]; then
      sed -i "s|^\(# Depois de editar: systemctl --user restart\) .*|\1 $LEGACY_NAME|" "$OAUTH_ENV"
      mv "$OAUTH_ENV" "$LEGACY_OAUTH_ENV"
    fi
    rmdir "$CONFIG_DIR" 2>/dev/null
    if [[ $legacy_stopped == true ]]; then
      systemctl --user start "$LEGACY_NAME.service"
      wait_health "$LEGACY_URL" "O app antigo ($LEGACY_NAME)" "$LEGACY_NAME"
    fi
  elif [[ $fresh_install == false && ( $stopped == true || $started_new == true ) ]]; then
    systemctl --user start "$APP_NAME.service"
    wait_health "$URL" "A versão anterior do Bebop" "$APP_NAME"
  fi
}
trap cleanup EXIT

say "Compilando (Release)"
dotnet publish "$REPO/Trust-Finance.App" -c Release -o "$staging" --nologo -v quiet

# 2. Stop, then back the database up while nothing is writing to it — a new version may
#    migrate it on its first start. (The app also takes its own VACUUM INTO copy before
#    applying a migration.) The old-name app is stopped too: it holds the same port.
if systemctl --user is-active --quiet "$APP_NAME.service"; then
  systemctl --user stop "$APP_NAME.service"
  stopped=true
fi
if [[ $legacy_present == true ]] && systemctl --user is-active --quiet "$LEGACY_NAME.service"; then
  say "Parando o app antigo ($LEGACY_NAME)"
  systemctl --user stop "$LEGACY_NAME.service"
  legacy_stopped=true
fi

# 3. Migrate the data folder from the old name: backup first, then a rename (same
#    filesystem), and only when the new folder does not exist yet — never a merge.
#    "Exists" means "holds a database": a Bebop folder without one is moved aside.
if [[ $legacy_present == true && -f "$LEGACY_DATA/trustfinance.db" ]]; then
  if [[ -f "$DATA/trustfinance.db" ]]; then
    say "AVISO: $DATA já tem um banco, que continua sendo o usado. O banco antigo NÃO foi migrado nem apagado: segue em $LEGACY_DATA (o app avisa na tela)."
    backup_db "$DATA"
  else
    backup_db "$LEGACY_DATA"
    rmdir "$DATA" 2>/dev/null || true
    if [[ -e "$DATA" ]]; then
      aside="$DATA.sem-banco-$(date +%Y%m%d-%H%M%S)"
      mv -T "$DATA" "$aside"
      say "$DATA não tinha banco; o que havia nela foi guardado em $aside"
    fi
    mkdir -p "$(dirname "$DATA")"
    mv -T "$LEGACY_DATA" "$DATA"
    moved_data=true
    say "Dados movidos: $LEGACY_DATA → $DATA"
  fi
else
  backup_db "$DATA"
fi
# Reported from where it is now: after a migration the backups folder moved with the data.
[[ -n "$BACKUP_NAME" ]] && say "Backup do banco: $DATA/backups/$BACKUP_NAME"

# Data folder: private to you. Other users on this machine cannot read your finances.
mkdir -p "$DATA"
chmod 700 "$DATA"
find "$DATA" -maxdepth 1 -type f -name '*.db*' -exec chmod 600 {} +

# 4. Google/GitHub keys live outside the repository, readable only by you. Moved from the
#    old name if there; otherwise the template starts empty — a provider without keys
#    stays off — and is never overwritten.
mkdir -p "$CONFIG_DIR"
chmod 700 "$CONFIG_DIR"
if [[ $legacy_present == true && -f "$LEGACY_OAUTH_ENV" && ! -f "$OAUTH_ENV" ]]; then
  mv "$LEGACY_OAUTH_ENV" "$OAUTH_ENV"
  moved_oauth=true
  sed -i "s|^\(# Depois de editar: systemctl --user restart\) .*|\1 $APP_NAME|" "$OAUTH_ENV"
  say "Chaves de login movidas para $OAUTH_ENV"
fi
if [[ ! -f "$OAUTH_ENV" ]]; then
  ( umask 077; cat > "$OAUTH_ENV" <<OAUTH
# Chaves do login com Google e GitHub (passo a passo: docs/login-externo.md no repositório).
# Deixe em branco o que não for usar: o botão daquele provedor simplesmente não aparece.
# Depois de editar: systemctl --user restart $APP_NAME
Auth__Google__ClientId=
Auth__Google__ClientSecret=
Auth__GitHub__ClientId=
Auth__GitHub__ClientSecret=
# Usuários do GitHub (o @ do perfil, sem o @) que podem entrar sem conectar antes em
# Meu perfil: no primeiro login vira um usuário novo, sem senha. Separe por vírgula.
# Em branco: só entra quem já foi conectado em Meu perfil.
Auth__GitHub__AllowedLogins=
OAUTH
  )
  say "Modelo das chaves de login criado: $OAUTH_ENV"
elif ! grep -q '^[[:space:]]*#\?[[:space:]]*Auth__GitHub__AllowedLogins=' "$OAUTH_ENV"; then
  # An existing file is never edited (it holds secrets): only point out the new setting.
  say "Aviso: $OAUTH_ENV não tem a linha Auth__GitHub__AllowedLogins."
  say "  Para entrar pelo GitHub sem senha, acrescente: Auth__GitHub__AllowedLogins=<seu usuário do GitHub>"
  say "  (detalhes em docs/login-externo.md). Em branco ou sem a linha, nada muda."
fi
chmod 600 "$OAUTH_ENV"

# Swap: an atomic exchange when there is an old version (which then sits in $staging,
# ready for a rollback), a plain rename on a first install.
if [[ -d "$LIB" ]]; then
  mv -T --exchange "$staging" "$LIB"
  previous="$staging"
else
  mv "$staging" "$LIB"
fi
staging=""

# 5. The service. Listens on loopback only: nothing else on the network can reach it.
mkdir -p "$UNIT_DIR"
cat > "$UNIT" <<UNIT
[Unit]
Description=Bebop (finanças de bordo)
After=network.target

[Service]
Type=simple
WorkingDirectory=$LIB
ExecStart=$LIB/TrustFinance --urls $URL
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=Browser__Launch=false
$DB_ENV
Environment=DOTNET_ROOT=$(dirname "$(readlink -f "$(command -v dotnet)")")
Environment=DOTNET_CLI_TELEMETRY_OPTOUT=1
# The leading "-": a missing file is not an error, the providers just stay off.
EnvironmentFile=-$OAUTH_ENV
Restart=on-failure
RestartSec=3
UMask=0077
NoNewPrivileges=true

[Install]
WantedBy=default.target
UNIT

systemctl --user daemon-reload
started_new=true
systemctl --user enable --now "$APP_NAME.service" >/dev/null

# 6. The launcher: its own window, its own browser profile (so extensions and agents in
#    your everyday browser never share the app's session).
mkdir -p "$BIN"
cat > "$BIN/$APP_NAME" <<'LAUNCHER'
#!/usr/bin/env bash
set -euo pipefail
URL="__URL__"

# Wait for the service (it may still be starting right after login).
for _ in $(seq 1 30); do
  curl -fs -o /dev/null "$URL/health" && break
  systemctl --user start __NAME__.service 2>/dev/null || true
  sleep 0.5
done

for browser in brave brave-browser google-chrome google-chrome-stable chromium chromium-browser microsoft-edge; do
  if command -v "$browser" >/dev/null; then
    path="$(readlink -f "$(command -v "$browser")")"
    # A snap browser can only write inside ~/snap/<name>; anything else gets its own folder.
    if [[ "$path" == /snap/* || -d "$HOME/snap/${browser%%-*}" ]]; then
      profile="$HOME/snap/${browser%%-*}/common/__NAME__-profile"
    else
      profile="$HOME/.config/__NAME__/browser-profile"
    fi
    mkdir -p "$profile"
    exec "$browser" --app="$URL" --class=Bebop --user-data-dir="$profile" \
      --no-first-run --no-default-browser-check "$@" >/dev/null 2>&1
  fi
done

exec xdg-open "$URL"
LAUNCHER
sed -i "s|__URL__|$URL|; s|__NAME__|$APP_NAME|g" "$BIN/$APP_NAME"
chmod +x "$BIN/$APP_NAME"

# The account command: list users, create one, set a password. Same binary, same
# database as the service. Sign-up is closed in the app, so this is how users are made.
cat > "$BIN/$APP_NAME-admin" <<ADMIN
#!/usr/bin/env bash
# $APP_NAME-admin usuarios | criar <email> <nome> | senha <email>
set -euo pipefail
export DOTNET_ROOT="$(dirname "$(readlink -f "$(command -v dotnet)")")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
$DB_EXPORT
umask 077
exec "$LIB/TrustFinance" admin "\$@"
ADMIN
chmod 700 "$BIN/$APP_NAME-admin"

# 7. Menu entry and icon.
mkdir -p "$ICON_DIR" "$APPS_DIR"
cp "$REPO/Trust-Finance.App/wwwroot/icon.svg" "$ICON_DIR/$APP_NAME.svg"
cat > "$DESKTOP" <<DESKTOPFILE
[Desktop Entry]
Type=Application
Name=Bebop$([[ "$APP_NAME" != bebop ]] && echo " ($APP_NAME)")
GenericName=Finanças pessoais
Comment=Gastos, recebimentos, freelas, investimentos e metas
Exec=$BIN/$APP_NAME
Icon=$APP_NAME
Terminal=false
Categories=Office;Finance;
StartupWMClass=Bebop
Keywords=finanças;dinheiro;gastos;metas;investimentos;bebop;
DESKTOPFILE

# The desktop icon: a copy of the menu entry, executable and marked trusted so GNOME
# launches it on a double click instead of asking "Allow launching?" every time.
if [[ -n "$DESKTOP_ICON" ]]; then
  cp "$DESKTOP" "$DESKTOP_ICON"
  chmod +x "$DESKTOP_ICON"
  gio set "$DESKTOP_ICON" metadata::trusted true 2>/dev/null || true
fi

# 8. Wait until it answers, so "installed" means "working". If the new version does not
#    come up, put the previous one back (and, after a migration, the old app: see cleanup).
healthy=false
for _ in $(seq 1 40); do
  if curl -fs -o /dev/null "$URL/health"; then healthy=true; break; fi
  sleep 0.5
done

if [[ $healthy == true ]]; then
  done_ok=true
  [[ -n "$previous" ]] && rm -rf "$previous"
  previous=""
  # Only now, with Bebop answering, does the old-name install go away.
  if [[ $legacy_present == true ]]; then
    say "Removendo o app antigo ($LEGACY_NAME)"
    remove_install "$LEGACY_NAME"
    rmdir "$HOME/.config/$LEGACY_NAME" 2>/dev/null || true
    if [[ -d "$LEGACY_DATA" ]]; then say "Os dados antigos não foram movidos e continuam em $LEGACY_DATA"; fi
  fi
  update-desktop-database "$APPS_DIR" >/dev/null 2>&1 || true
  gtk-update-icon-cache -q "$HOME/.local/share/icons/hicolor" >/dev/null 2>&1 || true
  say "Pronto. Abra \"Bebop\" no menu de apps ou rode: $APP_NAME"
  say "Contas e senhas: $APP_NAME-admin usuarios | criar <email> <nome> | senha <email>"
  exit 0
fi

echo "A nova versão não respondeu em $URL/health — voltando atrás. Motivo: journalctl --user -u $APP_NAME -n 50" >&2
exit 1   # the trap puts the previous version, the database and (if any) the old app back
