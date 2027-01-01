# Plano: Trust Finance como app pessoal

Fila de trabalho do terminal **implementador**. O **revisor** revisa cada item ao final.
Marque `[x]` ao concluir. Branch: `app-pessoal`.

## Ordem de execução
Laptop primeiro. Ordem: **1 → 2 → 5 → 6** (já dá para usar no dia a dia) → **3 → 4** → 8. O item 7 (celular) está adiado.

## Regras
- Nunca rodar contra `~/.local/share/TrustFinance/trustfinance.db` (dados reais; backup em `trustfinance.db.bak-2026-12-03`). Use `ConnectionStrings__Default="Data Source=/tmp/tf-dev.db"`.
- Visual "produto Apple": poucos campos, ação principal óbvia, nada de jargão.
- Visual estilo Apple já aplicado (commit f61b7eb: `app.css` + `ChartPalette.cs`). Use as classes existentes (.btn-primary, .btn-soft, .chip, .card...).

## 1. Registro rápido  ✅ (E2E no navegador: QuickAddFlowTests)
- [x] Correções da revisão: corrida em EnsureDefaults (teste paralelo), excluir categoria com lançamentos é recusado (FK Restrict), data mantida + botão "Hoje", aviso de data futura, "12." aceito, transferência não muda a sugestão, PageTests com "Adicionar gasto"/inputmode, duplo clique não mostra erro.
- [x] `CategoryService.EnsureDefaultsAsync(userId)`: usuário sem categorias ganha Salário, Freelas, Mercado, Alimentação, Transporte, Moradia, Contas, Lazer, Saúde, Educação, Assinaturas, Outros. Chamar no dashboard e em lançamentos.
- [x] `Money.TryParse` aceita "12,50", "1.234,56", "R$ 12", "12.5"; com testes.
- [x] Componente `Components/Shared/QuickAdd.razor` no topo do dashboard (inclusive no estado vazio): alternância Gasto/Recebimento, Valor (`type=text inputmode=decimal`, autofocus), Descrição, Data (padrão hoje), Categoria pré-selecionada (última usada para o tipo). Conta padrão = primeira de `AccountService.GetAllAsync`. Confirmação "Gasto de R$ X salvo". Bloquear duplo clique.

## 2. Menu simples
- [x] `MainLayout.razor` (Freelas entra no menu junto com a tela, no item 3): principais = Visão geral, Lançamentos, Freelas (`/freelas`), Investimentos (`/carteira`), Metas (`/metas`). O resto (Contas, Recorrentes, Categorias, Renda fixa, Mercado, Proventos, Impostos, Minha conta, Auditoria, Configurações) dentro de um `<details class="nav-more">` "Mais".

## 3. Freelas
- [x] Domínio pronto (com testes): `Domain/Entities/FreelanceJob.cs`, `Domain/Freelance/FreelanceSummary.cs`.
- [x] Mapping `FreelanceJobMap` (Amount precision 18,2; índice UserId+Status; FK Transaction `SetNull`; Version concurrency token) + DbSet + label em `AuditLabels`.
- [x] `FreelanceService`: listar, criar, editar (com versão), mudar status, `MarkPaidAsync` (cria Receita "Freela: {Projeto} ({Cliente})" na categoria Freelas, num único SaveChanges), `UndoPaymentAsync` (apaga a receita), excluir (se pago, mantém a receita).
- [x] Página `/freelas`: 3 números (A receber, Em andamento, Recebido no ano) + atrasados; form curto (Cliente, Projeto, Valor, Prazo); lista por situação com ações Começar / Entregar / Marcar como pago / Editar / Excluir.
- [x] Card de freelas no dashboard.
- [x] Testes de domínio e serviço.

## 4. Metas com objetivo
- [x] Domínio pronto (com testes): `Domain/Entities/SavingsGoal.cs`, `Domain/Planning/GoalPlan.cs` (`GoalPlan.For`, `Surplus.MonthlyAverage`).
- [x] Mapping `SavingsGoalMap` + DbSet (feito no item 5)
- [x] `SavingsGoalService` (CRUD + Deposit, com versão).
- [x] Seção "Seus objetivos" no topo de `/metas`: nome, alvo, prazo, guardado, barra de progresso, "faltam R$ X → R$ Y/mês", comparação com a sobra média real ("no ritmo atual: chega em mmm/aaaa"). Botão "Guardar dinheiro".
- [x] Card das metas no dashboard. Testes de `GoalPlan` (fim de mês, prazo vencido, meta atingida, sobra zero/negativa).

## 5. Migração
- [x] (migração `20261203200059_FreelanceAndGoals`: tabelas FreelanceJobs e SavingsGoals + FK Transactions→Categories Restrict; testada contra banco antigo com dados e contra cópia do banco real) `dotnet tool restore && dotnet ef migrations add FreelanceAndGoals --project Trust-Finance.Data --startup-project Trust-Finance.Data`.

## 6. Rodar como app no Linux
- [x] (testado numa instalação isolada `tf-test`: serviço, só loopback, login com cookie Secure em localhost, backup antes de migrar, permissões 700/600; desinstalação limpa) `scripts/install-linux.sh`: `dotnet publish -c Release` → `~/.local/lib/trust-finance`; serviço `systemd --user` (`--urls http://localhost:5062`, `Browser__Launch=false`, `Restart=on-failure`); `chmod 700 ~/.local/share/TrustFinance`; launcher `~/.local/bin/trust-finance` que abre `--app=http://localhost:5062` no Chrome/Chromium/Brave (fallback `xdg-open`); `.desktop` com ícone. Rodar o script de novo = atualizar.
- [x] `manifest.webmanifest` + ícone (`wwwroot/icon.svg`; theme-color do item 8 também ajustado), para "Instalar app".
- Obs.: o cookie é `Secure` fora de Development; navegadores aceitam isso em `http://localhost`. Não acessar via IP.

## 7. Celular — ADIADO (decisão do dono em 03/12/2026: por enquanto só laptop)
- [ ] (não fazer agora) Barra de abas inferior no celular.
- [ ] (não fazer agora) Documentar Tailscale + `tailscale serve --bg 5062` (HTTPS na tailnet) + `Hosting__BehindProxy=true`.

## 8. Ajustes de visual (sugeridos pelo agente de design)
- [ ] `App.razor`: override de cor de destaque usar `:root, :root[data-theme="dark"]` (hoje some no tema escuro).
- [x] `App.razor`: meta `theme-color` → #000000 (escuro) / #F2F2F7 (claro).
- [ ] `MainLayout.razor`: botão de tema com ícone sol/lua em vez de texto.
- [ ] Conferir os gráficos do dashboard num navegador de verdade (no headless não renderizaram).

## Correções da revisão 2/5/6
- [x] Instalação: compila antes de parar; pasta temporária em ~/.local/lib + `mv -T --exchange`; build quebrado mantém a versão antiga no ar; versão nova sem /health volta para a anterior; desinstalar apaga os perfis do navegador (inclusive snap).
- [x] Recorrências → Categoria agora Restrict; excluir categoria usada por recorrência é recusado. Migração regenerada: `20261203201313_FreelanceAndGoals`.
- [x] App faz `VACUUM INTO` ao lado do banco antes de aplicar migrações pendentes (`MigrationBackup`).
- [x] `EnsureDefaultsAsync` só engole SQLITE_CONSTRAINT (19); o resto é logado e propagado.

## 9. Ícone na área de trabalho
- [x] `install-linux.sh`: copiar o `.desktop` para `$(xdg-user-dir DESKTOP)`, `chmod +x` e `gio set ... metadata::trusted true` (agora o script faz; testado em `tf-test`). Desinstalar remove.


## 10. Login com Google e GitHub (decisão do dono em 03/12/2026)
Requisitos do dono: entrar com Gmail e GitHub; continuar usando se a internet cair enquanto está logado; logar só 1 vez a cada 7 dias.
- [x] Sessão: cookie `tf.auth` com `ExpireTimeSpan = 7 dias` e `SlidingExpiration = false` (vence 7 dias após o login), `IsPersistent = true` (sobrevive a fechar o app/reiniciar). Depois de logado nada depende de internet: o cookie é validado localmente.
- [x] Provedores: `Microsoft.AspNetCore.Authentication.Google` e `AspNet.Security.OAuth.GitHub`. Só são registrados se houver ClientId/Secret configurados (`Auth:Google:*`, `Auth:GitHub:*`); sem eles, os botões nem aparecem.
- [x] Segredos FORA do repo: `~/.config/trust-finance/oauth.env` (chmod 600), lido pelo serviço via `EnvironmentFile=-` no unit do systemd. `install-linux.sh` cria o arquivo modelo vazio se não existir.
- [x] Tabela `ExternalLogins` (Provider, ProviderKey, Email, UserId; índice único Provider+ProviderKey) + migração.
- [x] SEM auto-cadastro: login externo só entra se a identidade já estiver vinculada. Vincular em "Minha conta" → "Conectar Google/GitHub" (exige estar logado). Exigir e-mail verificado do provedor. Desvincular também.
- [x] Senha continua existindo como plano B (internet fora quando a sessão vencer).
- [x] Botões "Continuar com Google" / "Continuar com GitHub" na tela de login, estilo Apple.
- [x] Testes: provedor ausente → botões ocultos; identidade não vinculada → recusada com mensagem; vínculo duplicado recusado; cookie expira em 7 dias sem renovar.
- [x] `docs/login-externo.md`: passo a passo para criar o OAuth app no Google Cloud (redirect `http://localhost:5062/signin-google`) e no GitHub (callback `http://localhost:5062/signin-github`) e onde colar as chaves.
- [x] Feito em 03/12/2026: migração `ExternalLogins`, `ExternalAuth` (endpoints `/entrar/{provedor}`, `/conta/conectar|desconectar/{provedor}`, `/entrar/concluir`), seção em Minha conta, testes (13 HTTP + 9 de serviço). Ensaio em produção no `tf-test`: cookie 7,00 dias Secure/HttpOnly, botão só com chave, redirect para o Google com `/signin-google`. Bug achado e corrigido: `/\host` passava no filtro de URL de retorno (login por senha também).
- [x] Instalação real atualizada 19:36; `~/.config/trust-finance/oauth.env` criado vazio (600). Falta o dono criar as chaves (docs/login-externo.md).
- [x] GitHub sem senha (decisão do dono em 04/12/2026): `Auth:GitHub:AllowedLogins` (env `Auth__GitHub__AllowedLogins`, vírgulas, sem diferença de maiúsculas). Identidade não vinculada + usuário do GitHub na lista + e-mail verificado → cria usuário NOVO (nome = usuário do GitHub, e-mail verificado, sem senha), vincula pelo id numérico e entra (7 dias). E-mail já usado por outro usuário → recusa ("Já existe um usuário…"), sem fundir. Fora da lista ou lista vazia → como antes. Google não muda. Testes: 10 de serviço + 6 HTTP com GitHub falso no backchannel. Modelo do `oauth.env` e `docs/login-externo.md` atualizados.
- [x] Revisão do auto-cadastro: conta sem senha não desconecta a última forma de entrar (serviço recusa, Meu perfil esconde o botão, sem a frase "senha continua funcionando"); Meu perfil sem senha mostra `bebop-admin senha <email>` no lugar do formulário; lista aceita `@usuario`; dica do Google mantida no login; instalador só avisa se o `oauth.env` existente não tiver `Auth__GitHub__AllowedLogins`; teste de corrida do cadastro (arquivo temporário, duas conexões).
- [x] Tela de login: "ou / Continuar com GitHub" agora fica dentro do cartão "Embarcar", abaixo do botão (antes era um segundo cartão ao lado, desalinhado).
- [x] `Auth__GitHub__AllowedLogins` preenchido no `~/.config/bebop/oauth.env` e instalação real atualizada em 01/01/2027.

## Correções da revisão de segurança do login
- [x] 🔴 Cadastro fechado por padrão (`Auth:AllowRegistration=false`): `/registrar` responde 404 (GET e POST), link "Crie uma" some. Usuários vêm do `trust-finance-admin` (usuarios | criar | senha; senha lida sem eco).
- [x] `SecurityStamp` no usuário e no cookie, conferido a cada requisição (`OnValidatePrincipal`) e a cada minuto com a página aberta (`SessionRevalidator`). Troca ao mudar/redefinir senha, desconectar provedor e "Sair de todos os dispositivos". Migração `SecurityStamp` (contas antigas ganham carimbo aleatório; sessões anteriores encerram uma vez).
- [x] Antiforgery inválido → 400. `docs/login-externo.md`: usar `localhost`, não `127.0.0.1`.
- [x] Instalação real atualizada 19:46 (backup `backups/trustfinance-20261203-194601.db`).

## Correções da revisão de Freelas/Metas
- [x] Data estimada sem o mês adiantado; contagem de meses pelo dia do prazo (`GoalPlan.MonthsToSaveIn`); aviso "suas metas pedem R$ X/mês e sobram R$ Y".
- [x] "Recebi" pede a data (padrão hoje); nos lançamentos, recebimento de freela tem selo "Freela", "Desfazer pagamento" e aviso ao excluir.
- [x] `AccountService.GetAllAsync`: corrida da primeira conta tratada (código 19 + releitura), com teste.
- [x] Extra: logs do EF Core em Warning fora de Development (journal sem SQL).
- [x] Instalação real atualizada em 03/12/2026 19:28 (backup `backups/trustfinance-20261203-192823.db`).

## Para o revisor ficar de olho
- ✅ Resolvido: excluir categoria com lançamentos agora é recusado (FK em `TransactionMap` → Restrict).
- Item 6 instala o app e o serviço vai MIGRAR o banco real na primeira subida (backup `.bak-2026-12-03` existe; o script também faz backup antes).

## 11. Novo nome: Bebop (decisão do dono em 03/12/2026)
Referência: a nave de Cowboy Bebop. Os usuários são os **cowboys**.
- [x] Nome visível: título das páginas, marca na barra lateral, tela de login, manifest, `.desktop`, ícone novo (nave/estética cyberpunk, sem logo/arte do anime).
- [x] Usuários = cowboys na interface, com moderação: "Bem-vindo a bordo, cowboy", "Minha conta" → "Meu perfil", o login diz "Embarcar", e ao sair aparece "See you, space cowboy…".
- [x] Comandos: `bebop` (abre o app) e `bebop-admin` (antigo trust-finance-admin). Serviço systemd `bebop.service`, app em `~/.local/lib/bebop`, `.desktop` `bebop.desktop` (inclusive na área de trabalho).
- [x] Migração da instalação: o instalador remove o serviço, os atalhos e os comandos antigos `trust-finance*`; move `~/.config/trust-finance/oauth.env` → `~/.config/bebop/oauth.env`; move a pasta de dados `~/.local/share/TrustFinance` → `~/.local/share/Bebop` SÓ depois de um backup e só se o destino não existir (o app procura no lugar novo e, se não achar, no antigo). A porta 5062 continua (as URLs do Google/GitHub não mudam).
- [x] Não renomear agora os namespaces/projetos C# (`TrustFinance.*`) nem o repositório no GitHub: isso fica para o dono decidir.
- [x] Repositório no GitHub e pasta local renomeados para `Bebop` em 01/01/2027. Os projetos C# seguem com o nome antigo.
- [x] Atualizar README, docs/login-externo.md e as skills/agentes que citam os nomes antigos.

## 12. Estudos (decisão do dono em 01/01/2027)
Acompanhar o avanço acadêmico do ano. Escopo escolhido: cursos, certificados, livros e TCC/pesquisa (sem notas, agenda de provas nem horas de estudo).
- [x] `StudyItem` (total em %, aulas, horas, páginas ou capítulos; prazo, instituição e link http/https opcionais), `StudySummary`, `StudyService`, migração `Studies`.
- [x] Página `/estudos` no menu principal: em andamento, concluídos no ano, atrasados; "Registrar avanço" com data, "Concluí", ritmo por semana até o prazo. Cartão na Visão geral.
- [x] Testes de domínio, serviço, página e navegador. Migração ensaiada numa cópia do banco real.

## Para resolver
- [ ] `Microsoft.Extensions.Validation` 10.0.0 (dependência indireta) tem vulnerabilidade alta (GHSA-rqwp-67g9-2w53); o passo de vulnerabilidades do CI reprova.
- [ ] `QuickAddFlowTests.An_Income_Typed_With_Comma…` falhou uma vez em 01/01/2027 e não se repetiu; causa não encontrada.
