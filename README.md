# Controle Financeiro

Minimal API .NET 10 + PostgreSQL + app React que substituem a planilha `financeiro gk`.

## Como rodar

```powershell
docker compose up -d --build     # um só container: PostgreSQL + API + app web em http://localhost:8080
```

**Um único container** (`Dockerfile` na raiz, imagem `controle-financeiro`): base `postgres:17-alpine` com o runtime
ASP.NET 10. O script `docker/iniciar.sh` sobe o PostgreSQL, espera ficar pronto e sobe a API (usuário sem privilégios),
que aplica migrations pendentes e **serve também o front** (build do React em `wwwroot`). Se um dos dois cair, o container
encerra e o `restart: unless-stopped` recomeça; no `stop`, o PostgreSQL desliga limpo. Porta 8080 = app + API;
5432 fica exposta só em `127.0.0.1`, para ferramentas de banco.

**App web** (`web/`, React 19 + Vite + TypeScript, TanStack Query, Recharts): login com troca de senha obrigatória,
Dashboard com filtro **Eu | Família**, Projeção, Gastos, Receitas, Importação (extratos e transferências), Financiamentos,
Contas, Tags e Usuários (admin).
Para desenvolver o front: `cd web; npm install; npm run dev` → http://localhost:5173 (proxy de `/api` para o container em 8080).
Paleta dos gráficos validada para contraste e daltonismo nos temas claro e escuro (tokens em `web/src/styles.css`).

- O banco é **persistente**: os dados ficam no volume Docker `controlefinanceiro_pgdata` (nome fixo) e sobrevivem a
  `stop`, `down`, rebuild da API e reinício da máquina. Ao subir, a API só aplica migrations pendentes — nunca apaga dados.
- **Nunca** rode `docker compose down -v` nem `docker volume rm/prune` nesse volume: isso apaga os dados.
- Backup: `.\backup.ps1` (gera `backups/*.dump`). Faça antes de atualizar a API/migrations.
- Segredos (senha do banco, chave JWT, admin inicial) ficam em `.env` (não versionado; modelo em `.env.example`).
  A senha do Postgres só vale na criação do volume; para trocá-la depois use `ALTER USER` e atualize o `.env`.

Para depurar a API pela IDE, rode `dotnet run` em `src/ControleFinanceiro.Api` com `ASPNETCORE_ENVIRONMENT=Development`
e outra porta (ex.: `--urls http://localhost:5080`) — ela usa o **mesmo banco** do container pela porta 5432
(connection string e chave JWT em `dotnet user-secrets`). Para o front apontar para ela: `$env:API_URL="http://localhost:5080"; npm run dev`.

Documentação interativa: http://localhost:8080/docs (Scalar) · OpenAPI: `/openapi/v1.json` · exemplos em `ControleFinanceiro.Api.http`.

### Histórico da planilha
O período até o mês anterior ao início do controle vem da planilha `financeiro gk.ods`; daí em diante, só extratos.

```powershell
docker cp "financeiro gk.ods" controle-financeiro:/tmp/planilha.ods
docker exec -u app controle-financeiro dotnet ControleFinanceiro.Api.dll importar-planilha --email kaiqueg1@gmail.com --arquivo /tmp/planilha.ods --ate 2026-10
docker exec controle-financeiro rm /tmp/planilha.ods
```

Gastos vêm de `entrada_de_dados`; receitas, da aba `receita` (anos sem essa aba usam o total do mês). Fica numa conta
"Histórico da planilha" e aparece em Importação (pode ser desfeito e reimportado). O comando grava o **início do controle
por extratos** (`--inicio-extratos`, padrão: mês seguinte ao `--ate`) para o usuário e a família: linhas de extrato anteriores
são ignoradas, então importar um extrato que cubra meses da planilha não duplica nada.

### Financiamentos por linha de comando
Cadastra/atualiza um contrato (JSON no formato de `POST /api/financiamentos`) e liga a ele lançamentos existentes por
categoria (ex.: parcelas que vieram da planilha), para não contarem em dobro na projeção:

```powershell
docker cp contrato.json controle-financeiro:/tmp/f.json
docker exec -u app controle-financeiro dotnet ControleFinanceiro.Api.dll cadastrar-financiamento --email kaiqueg1@gmail.com --json /tmp/f.json --vincular-categorias "financiamento santa paula"
```

### Usuários
O registro público fica desligado no Docker. Para criar um usuário (ou redefinir a senha de um existente) com senha
**temporária** — a troca é obrigatória no primeiro login:

```powershell
"<senha temporária>" | docker exec -i -u app controle-financeiro dotnet ControleFinanceiro.Api.dll criar-usuario --email x@y.com --nome "Nome" [--admin]
```

Família (transferências entre membros não contam como receita/despesa):

```powershell
docker exec -u app controle-financeiro dotnet ControleFinanceiro.Api.dll definir-familia --nome "Família Bispo" --emails a@x.com,b@y.com
```

Um admin também pode usar `POST /api/usuarios` e `POST /api/usuarios/{id}/redefinir-senha` (sempre temporárias).
Enquanto `usuario.deveTrocarSenha = true` (retornado no login), toda rota responde 403 com `codigo: "troca_senha_obrigatoria"`,
exceto `/api/auth/alterar-senha`, `/me`, `/logout` e `/refresh`. A troca devolve novos tokens já liberados.

### Produção
Defina `ConnectionStrings__Postgres`, `Jwt__Key` (≥ 32 bytes), `Cors__Origens__0`, use `Auth__PermitirRegistroPublico=false`
e `Api__ExporDocumentacao=false`. Valide migrations em homologação antes de aplicar em produção.

## Mapeamento planilha → API

| Planilha | Tabela | Endpoint |
|---|---|---|
| `entrada_de_dados` (ano, mês, recorrente, despesa, valor, checklist) | `transacoes` (Tipo=Debito) | `/api/gastos` |
| `receita` | `transacoes` (Tipo=Credito) | `/api/receitas` |
| `dashboard` / `planilha_dinamica` | — (agregações) | `/api/dashboard` |
| `simulacoes` (financiamentos) + imagens | `financiamentos` 1:N `financiamento_lancamentos` | `/api/financiamentos` |
| extratos bancários | `arquivos_importados` 1:N `transacoes` | `/api/importacao` |
| — | `contas` (banco, agência, conta), `tags`, `transacao_tags` | `/api/contas`, `/api/tags` |
| — | `projecoes` | `/api/dashboard/projecao` |
| — | Identity (`usuarios`, `papeis`, …) + `refresh_tokens` | `/api/auth`, `/api/usuarios` (Admin) |

Todas as tabelas financeiras têm `usuario_id`; cada usuário só enxerga os próprios dados.

## Regras importantes

**Classificação** (coluna "recorrente" da planilha): `Recorrente`, `Pontual`, `Investimento`, `CartaoCredito`, `Transferencia`, `NaoClassificado`.
`Categoria` é o item da despesa (ex.: "condominio santa paula") e agrupa dashboard e projeção.

**Importação — fonte dos lançamentos**: aceita OFX (conta e cartão), CSV do Nubank e PDF do **Itaú** (extrato conta corrente)
e do **Nubank** (extrato da conta). A conta (banco, agência, número, titular) é identificada pelo próprio arquivo.
- **Sem duplicidade**: por conta, cada par (data, valor) só entra quantas vezes ainda faltar. Se o arquivo tem N lançamentos
  de R$ 78,00 em 02/10 e a conta já tem E, entram N − E. Vale para o mesmo extrato em formatos diferentes (OFX × PDF),
  extratos com períodos sobrepostos e dias que vieram incompletos num extrato anterior. O mesmo arquivo de novo → 409.
- **Família e transferências internas**: usuários da mesma família (`definir-familia` ou `PUT /api/usuarios/{id}/familia`)
  têm as contas reconhecidas entre si. Viram `Transferencia` — fora de receita, despesa e projeção:
  - **pares**: débito numa conta e crédito de mesmo valor em outra conta da família (até 2 dias), com evidência
    (número da outra conta, nome ou CPF parcial do titular). Ex.: Pix Itaú → Nubank do Kaique; Kaique ⇄ Gessica;
  - **internas sem par**: lançamento que cita nome/CPF parcial de um titular da família ou o número de outra conta da família,
    cuja outra ponta não foi importada. Ex.: Gessica → Itaú dela; Kaique ← BMG/Celcoin dele;
  - **estornos**: débito e crédito iguais no mesmo dia (ordem de ações não executada) ou "Estorno - X".
  Conferir/ajustar: `GET|POST /api/importacao/transferencias`, `DELETE /api/importacao/transferencias/{id}` (a linha não é
  remarcada depois), `POST /api/importacao/conciliar`. A conta guarda só os 6 dígitos centrais do CPF (já exibidos mascarados
  pelos bancos), lidos do cabeçalho dos PDFs.
- Classificação automática: mesma descrição de linha já classificada herda categoria/classificação/tags; aplicação e
  resgate RDB → `Transferencia`; compra de FII/ações → `Investimento`; pagamento de fatura → `CartaoCredito`.
- **Os extratos são a única entrada de dados**: débitos são os gastos e créditos são as receitas (exceto `Transferencia`).
  Não há criação/exclusão manual; gastos e receitas são classificados com `PUT /api/gastos/{id}` e `PUT /api/receitas/{id}`.
  Receita classificada como `Recorrente` (ex.: salário) entra na projeção como receita fixa.
- **Parcelas de financiamento**: débitos cuja descrição contém o `identificadorExtrato` do financiamento (padrão Caixa:
  "CAIXA - HABITACAO") e cujo valor está a até 15% da parcela esperada são vinculados ao contrato mais próximo (um por mês)
  e saem da base da projeção. Pagamentos posteriores à data de referência do saldo registram a parcela e atualizam o saldo.
  Roda a cada importação, ao cadastrar/alterar um financiamento e em `POST /api/financiamentos/vincular-extratos`.
Classificação: `PUT /api/importacao/linhas/{id}` (uma linha, com `aplicarEmSemelhantes`) e `POST /api/importacao/linhas/classificar` (lote, adiciona/remove tags).

**Financiamentos**: taxa mensal = nominal/12 (padrão Caixa). Informando `valorParcelaAtual`, os encargos (seguros MIP/DFI + taxa)
são deduzidos automaticamente. Pagamento de parcela e amortização extraordinária (reduzir prazo ou parcela) atualizam saldo e prazo;
o último lançamento pode ser estornado. Correção por TR não é considerada.
Os sistemas dos contratos das imagens foram **inferidos** a partir das parcelas da planilha (BH = Price, Santa Paula = SAC) — confirme no contrato.

**Projeção** (`POST /api/dashboard/projecao` com `taxaInflacaoAnual`): apaga as projeções a partir do próximo mês e recalcula 10 anos.
- Recorrentes/investimentos/cartão: média mensal do ano base, corrigida pela inflação a cada ano.
- Pontuais (IPTU, taxa do lixo…): repetidos no mesmo mês do ano em que ocorreram, corrigidos.
- Financiamentos ativos: tabela SAC/Price a partir do saldo atual (sem inflação).
- Receitas marcadas como `recorrente`: média mensal (reajuste opcional).
- Gastos vinculados a um financiamento (`financiamentoId`) ou com `excluirDaProjecao` ficam fora da base — vincule os lançamentos de parcela para não contar duas vezes.
