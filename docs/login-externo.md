# Login com Google e GitHub

Este guia mostra como ligar o botão "Continuar com Google" e/ou "Continuar com GitHub".
Cada provedor leva uns 5 minutos. Você pode configurar só um.

## Como funciona (o resumo)

- **Você entra uma vez e fica logado 7 dias.** O prazo é fixo: usar o app não estica a sessão. A sessão sobrevive a fechar a janela e a reiniciar o laptop.
- **Depois de logado, nada depende de internet.** O app roda no seu laptop e confere a sessão localmente. Só o momento do login com Google/GitHub precisa de internet.
- **Por padrão, ninguém cria conta pelo Google/GitHub.** O botão só funciona para uma conta que **você conectou** em *Meu perfil*, estando logado. Uma conta do Google desconhecida é recusada.
- **Exceção opcional, só no GitHub:** os usuários do GitHub que você listar em `Auth__GitHub__AllowedLogins` podem entrar direto, sem o passo de conectar. Veja [Entrar com GitHub sem senha](#entrar-com-github-sem-senha-allowedlogins).
- **O e-mail precisa estar verificado** no Google/GitHub. Isso é conferido ao conectar e a cada login.
- **A senha continua valendo.** Ela é o plano B se a sessão vencer num dia sem internet.
- **As chaves ficam fora do repositório**, em `~/.config/bebop/oauth.env`, que só o seu usuário consegue ler (permissão 600). Sem chave, o botão daquele provedor nem aparece.

> **Abra o app sempre por `http://localhost:5062`**, que é o endereço que o ícone e o menu
> usam. Não use `http://127.0.0.1:5062`: para o navegador são sites diferentes, a sessão
> não é compartilhada e o Google/GitHub recusam o retorno, porque o endereço cadastrado
> nas chaves é `localhost`.

## 1. Google

1. Abra <https://console.cloud.google.com/> e crie um projeto (ex.: *Bebop*). Se já tiver um projeto pessoal, pode usar.
2. Menu **APIs e serviços → Tela de consentimento OAuth** (ou *Google Auth Platform → Branding*):
   - Tipo de usuário: **Externo**.
   - Nome do app: *Bebop*; e-mail de suporte: o seu.
   - Em **Público-alvo / Usuários de teste**, adicione o **seu Gmail**. Com o app "em teste", só os e-mails dessa lista conseguem entrar, o que é exatamente o que queremos.
   - Escopos: não precisa adicionar nada além do padrão (`openid`, `email`, `profile`).
3. Menu **Credenciais → Criar credenciais → ID do cliente OAuth** (ou *Clients → Create client*):
   - Tipo: **Aplicativo da Web**.
   - **URIs de redirecionamento autorizados**: `http://localhost:5062/signin-google`
     (exatamente assim: `localhost`, não `127.0.0.1`, porta 5062 e sem barra no final).
4. Copie o **ID do cliente** (termina em `.apps.googleusercontent.com`) e a **Chave secreta do cliente**.

## 2. GitHub

1. Abra <https://github.com/settings/developers> → **OAuth Apps → New OAuth App**.
2. Preencha:
   - Application name: *Bebop*
   - Homepage URL: `http://localhost:5062`
   - **Authorization callback URL**: `http://localhost:5062/signin-github`
3. **Register application**. Copie o **Client ID**, clique em **Generate a new client secret** e copie o segredo. Ele só aparece uma vez.
4. Confira em <https://github.com/settings/emails> se o seu e-mail principal está **verificado**.

## 3. Onde colar as chaves

Abra o arquivo (o instalador já criou o modelo):

```bash
nano ~/.config/bebop/oauth.env
```

Preencha só o que for usar. Sem aspas e sem espaços em volta do `=`:

```ini
Auth__Google__ClientId=1234567890-abc.apps.googleusercontent.com
Auth__Google__ClientSecret=GOCSPX-xxxxxxxxxxxxxxxx
Auth__GitHub__ClientId=Ov23lixxxxxxxxxxxx
Auth__GitHub__ClientSecret=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx
# Opcional: quem pode entrar pelo GitHub sem conectar antes (veja abaixo).
Auth__GitHub__AllowedLogins=seu-usuario-do-github
```

Reinicie o app para ele ler as chaves:

```bash
systemctl --user restart bebop
```

Se o arquivo não existir, rode `scripts/install-linux.sh` de novo. Ele cria o modelo sem apagar nada. Numa instalação de antes do nome Bebop, o instalador move as chaves de `~/.config/trust-finance/oauth.env` para cá.

## 4. Conectar a sua conta (uma vez)

> Vai usar o GitHub e não tem senha? Pule este passo: use `Auth__GitHub__AllowedLogins`
> (próxima seção).

1. Abra o Bebop e embarque com **e-mail e senha**. Não lembra quais são? Rode
   `bebop-admin usuarios` para ver os e-mails e `bebop-admin senha <email>`
   para definir uma senha nova. O cadastro pela tela fica fechado de propósito.
2. Vá em **Mais → Meu perfil → Entrar com Google ou GitHub** e clique em **Conectar Google** (ou GitHub).
3. Autorize na tela do Google/GitHub. Você volta para *Meu perfil* com "Conta do Google conectada".

Pronto. Na próxima vez que a sessão vencer, é só usar **Continuar com Google** na tela de login.

Para desconectar, use o botão **Desconectar** na mesma tela. A senha continua funcionando.

## Entrar com GitHub sem senha (AllowedLogins)

Para quem não tem (ou não quer) senha: liste no `oauth.env` o seu **usuário do GitHub**
(o nome que aparece em `github.com/<usuário>`; com ou sem `@`, tanto faz). Vários? Separe por
vírgula. Maiúsculas e minúsculas também tanto faz.

```ini
Auth__GitHub__AllowedLogins=seu-usuario-do-github
```

Depois, `systemctl --user restart bebop` e **Continuar com GitHub** na tela de login.

O que acontece:

- **Primeiro login:** o Bebop cria um **usuário novo**, com o nome = seu usuário do GitHub e o
  e-mail = o e-mail principal **verificado** do GitHub, **sem senha**, e já entra (sessão de 7 dias,
  como qualquer login). Ele começa vazio: não é juntado a nenhum usuário que já exista.
- **Próximos logins:** entra no mesmo usuário. O vínculo é pelo **número interno** da conta do
  GitHub, não pelo nome, então trocar o nome de usuário no GitHub não cria outro usuário.
- **Recusado** quando: o usuário do GitHub não está na lista (mensagem de sempre: "não está
  conectada a nenhum usuário"); o e-mail não está verificado no GitHub; ou **já existe** um
  usuário no Bebop com aquele e-mail. Nesse último caso o Bebop **não** junta as contas sozinho
  (seria um jeito de tomar a conta de alguém). Se o usuário é seu: dê uma senha a ele com
  `bebop-admin senha <email>`, entre e conecte o GitHub em *Meu perfil* (passo 4).
- **Google não tem essa opção.** Continua só com contas conectadas em *Meu perfil*.
- **Lista vazia ou linha ausente:** tudo como antes, ninguém entra sem ter conectado.
- O usuário criado assim não tem senha. Se quiser um plano B para dias sem internet, defina
  uma com `bebop-admin senha <email>`. Em *Meu perfil*, a parte de senha mostra esse comando.
- **Não dá para desconectar o GitHub de um usuário sem senha** se ele for a única forma de
  entrar (você ficaria trancado fora dos seus dados). Defina uma senha antes, ou conecte também o Google.
- O instalador não mexe num `oauth.env` que já existe (ele guarda segredos). Se faltar a linha
  `Auth__GitHub__AllowedLogins`, ele só avisa na saída; acrescente-a à mão.

## Problemas comuns

| Mensagem / sintoma | O que fazer |
|---|---|
| O botão não aparece | Faltou o ID ou o segredo no `oauth.env`, ou o app não foi reiniciado. |
| Google: `redirect_uri_mismatch` | O URI cadastrado precisa ser exatamente `http://localhost:5062/signin-google`. |
| Google: "acesso bloqueado / app não verificado" | Adicione o seu Gmail em *Usuários de teste* na tela de consentimento. |
| "Esta conta do Google não está conectada a nenhum usuário" | Entre com senha e conecte em *Meu perfil* (passo 4). |
| "Esta conta do GitHub não está conectada a nenhum usuário" | Conecte em *Meu perfil* (passo 4) ou ponha seu usuário do GitHub em `Auth__GitHub__AllowedLogins` e reinicie o app. |
| "Já existe um usuário com o e-mail desta conta do GitHub" | Esse e-mail já é de um usuário do Bebop. Dê uma senha a ele (`bebop-admin senha <email>`), entre e conecte o GitHub em *Meu perfil*. |
| "O e-mail desta conta… não está verificado" | Verifique o e-mail no Google/GitHub e tente de novo. |
| Abriu por `127.0.0.1` e a sessão "sumiu", ou deu erro de retorno | Use `http://localhost:5062`: são sites diferentes para o navegador. |
| Esqueceu a senha | No terminal: `bebop-admin senha seu@email.com` (pede a senha nova sem mostrar). |
| Mudou a porta do app (`BEBOP_PORT`) | Atualize a porta nos dois endereços de callback. |

## Segurança

- **Nunca commite o `oauth.env`.** Ele fica fora do repositório de propósito.
- Se um segredo vazar, gere outro no Google/GitHub, troque no arquivo e reinicie o app.
- Para trocar de laptop, copie o `oauth.env` por um meio seguro, ou gere chaves novas.
- Desinstalar o app (`scripts/install-linux.sh --uninstall`) **mantém** o `oauth.env` e avisa onde ele está. Apague-o à mão se não for reinstalar.
