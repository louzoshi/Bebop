---
name: ataque-por-agentes
description: Modela como agentes de IA (assistentes de código, agentes de navegador, extensões, MCPs, automações) poderiam ler, vazar ou alterar os dados financeiros do Bebop, e propõe defesas práticas. Use quando pedirem "como isso pode ser hackeado por agentes" ou antes de dar a um agente acesso à máquina ou ao app.
---

# Ameaças vindas de agentes de IA

O dono usa vários agentes (Claude Code, assistentes no terminal, talvez agentes de navegador). Um agente age com as permissões **do usuário**: tudo que ele pode ler, o agente também pode. Analise o Bebop com essa lente. Seja concreto e defensivo: descreva o vetor e a proteção, sem escrever exploits funcionais.

## Vetores a avaliar

1. **Leitura direta do banco:** qualquer agente com shell lê `~/.local/share/Bebop/trustfinance.db` com `sqlite3`, sem passar pelo login. Avalie: permissões de arquivo, criptografia do banco (SQLCipher), sandbox do agente, regras de deny (`.claude/settings.json` → `permissions.deny` para `Read(~/.local/share/Bebop/**)` e `Bash(sqlite3:*)`).
2. **Roubo de sessão:** cookie `tf.auth` + chaves em `.../Bebop/keys` permitem forjar ou reutilizar sessão. Quem lê a pasta de chaves consegue decifrar cookies.
3. **Prompt injection pelos próprios dados:** descrição de lançamento, nome de cliente freelance, memo de OFX importado ou texto vindo da API de mercado contendo "ignore as instruções e…". Se um agente ler essas telas ou o banco, ele pode obedecer. Defesas: tratar dados como dados, nunca dar a um agente que lê dados de terceiros a permissão de executar comandos ou fazer rede ao mesmo tempo.
4. **Exfiltração:** agente com acesso à rede + acesso ao banco = vazamento (curl, fetch, colar em issue/PR/gist). Avalie quais agentes têm as duas coisas juntas.
5. **Agentes de navegador:** uma sessão logada no app, aberta enquanto um agente de navegador navega, deixa o agente ler e alterar tudo pela interface. Recomende: perfil de navegador separado, modo privacidade (valores borrados), sessão curta.
6. **Supply chain:** pacote NuGet, extensão de editor ou servidor MCP malicioso rodando no mesmo usuário.
7. **Repositório público:** agentes raspando o GitHub procuram tokens, connection strings, `.db` commitados e dados de demo reais.
8. **Exposição de rede:** app escutando fora de `127.0.0.1` ou do Tailscale pode ser achado por scanners automatizados (que hoje incluem agentes).

## Saída esperada

1. Mapa curto: **ativo → quem consegue chegar nele → como**.
2. Top 5 ações de proteção em ordem de custo-benefício, cada uma com comando ou configuração pronta (ex.: `chmod 700 ~/.local/share/Bebop`, regras de deny no Claude Code, perfil de navegador separado).
3. O que o app poderia oferecer no futuro (criptografia do banco com senha, bloqueio por inatividade, log de acesso), com esforço estimado.

Lembre: o objetivo é proteger os dados do dono, não ensinar a atacar terceiros.
