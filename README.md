# ChatCraft — operação do MVP

Este repositório contém o monólito ASP.NET Core e os arquivos para executá-lo com PostgreSQL em Docker Compose. O Compose publica somente o Caddy nas portas 80/443. O painel e os endpoints OAuth/webhook passam por HTTPS; PostgreSQL, endpoints de saúde e a rede entre serviços não são publicados.

## Camadas da aplicação

O Blazor Server e os endpoints HTTP compartilham o mesmo processo. O painel usa a API tipada de `ChatCraft.Application` por injeção de dependência. Cada operação valida a sessão do operador e abre seu próprio escopo, para que chamadas simultâneas do circuito não compartilhem um contexto de banco.

| Projeto | Responsabilidade |
| --- | --- |
| Web | Hospedar Blazor, autenticação por cookie e ciclo de execução do worker. |
| Application | Expor os contratos do painel, adaptar HTTP e iniciar o processamento de um job por escopo. |
| Service | Coordenar regras de automação, OAuth, ingestão, entrega, janelas de envio e rastreamento. |
| Domain | Manter entidades, estados e invariantes independentes da persistência. |
| Repository | Implementar consultas, gravações, transações e bloqueios do PostgreSQL. |
| Infrastructure | Configurar o contexto EF Core, mapeamentos, migrações, clientes da Meta e proteção de credenciais. |

A fila usa `FOR UPDATE SKIP LOCKED` para reservar jobs concorrentes. A abertura de links e a decisão de enviar um lembrete disputam o bloqueio da mesma entrega. Essas consultas ficam parametrizadas em Repository. Os testes de arquitetura verificam as dependências compiladas da Web e impedem referências diretas ao EF Core e ao Npgsql nas camadas superiores.

## Requisitos

- Docker Engine com Compose v2 (ou Docker Desktop com Compose v2).
- Um domínio público apontado para a VPS e as portas TCP 80 e 443 liberadas para o Caddy.
- Um arquivo de ambiente guardado fora deste repositório. Use [`.env.example`](.env.example) como modelo e copie para um diretório privado, por exemplo `C:\Users\...\chatcraft.env` no Windows ou `/etc/chatcraft/chatcraft.env` no Linux; substitua todos os placeholders. Restrinja a leitura ao operador do deploy (`chmod 600` no Linux). Não passe segredos em comandos registrados no histórico.
- Imagens `mcr.microsoft.com/dotnet/sdk:11.0`, `mcr.microsoft.com/dotnet/aspnet:11.0`, `postgres:18` e `caddy:2` disponíveis; no primeiro uso, faça `docker compose pull` antes da janela de deploy.

As chaves de ambiente necessárias incluem `PUBLIC_HOST`, `POSTGRES_PASSWORD`, `CHATCRAFT_RUNTIME_PASSWORD`, `CHATCRAFT_MIGRATOR_PASSWORD`, `OPERATOR_USERNAME`, `OPERATOR_PASSWORD`, `META_APP_ID`, `META_CONFIG_ID`, `META_REDIRECT_URI`, `META_GRAPH_API_VERSION`, `META_APP_SECRET` e `META_WEBHOOK_VERIFY_TOKEN`. `META_LOGIN_BASE_URL` é opcional e usa `https://www.facebook.com` por padrão. O app recebe `Tracking__PublicBaseUrl` como `https://PUBLIC_HOST` para montar links rastreáveis; cadastre `META_REDIRECT_URI` como URL exata separada, sem inferir callback do hostname. Gere as três senhas PostgreSQL como 64 caracteres hexadecimais (por exemplo, `openssl rand -hex 32`) para evitar delimitadores na connection string; use uma senha diferente para cada papel. Use credenciais fortes, exclusivas por ambiente. App Secret e Verify Token não são senhas de login do operador.

`META_FOLLOWER_LOOKUP_VALIDATED` permanece `false` até a prova CHCR-2 confirmar que o campo `is_user_follow_business` funciona com Unified Login e a conta/token adotados. Só habilite após evidência positiva. Se a verificação de seguidor for requisito obrigatório, indisponibilidade ou resultado incerto não libera a entrega; aguarde confirmação.

Na configuração de dados da Meta para esta versão, cadastre a URL pública HTTPS de instruções de exclusão `https://${PUBLIC_HOST}/exclusao-de-dados`. Não cadastre um callback automático POST de exclusão ainda. Isso só deve ser habilitado depois de validar, em conta de teste, a associação entre ASID e IGSID, a deduplicação de reentregas e a gravação do recibo de conclusão. O handler/documentação precisam exigir identidade validada e operação idempotente antes de excluir dados; reentregas não podem atingir outra identidade nem reativar worker ou envio de DM.

## Primeira instalação / atualização

Execute no diretório do projeto. No Linux, use `--env-file /etc/chatcraft/chatcraft.env`; no Docker Desktop, use o caminho absoluto do arquivo privado. A opção `--env-file` precisa aparecer em **cada** chamada abaixo.

```powershell
docker compose --env-file C:/caminho/privado/chatcraft.env pull db proxy
docker compose --env-file C:/caminho/privado/chatcraft.env build app migrate
docker compose --env-file C:/caminho/privado/chatcraft.env up -d --wait db
docker compose --env-file C:/caminho/privado/chatcraft.env --profile ops run --rm migrate
docker compose --env-file C:/caminho/privado/chatcraft.env up -d app proxy
docker compose --env-file C:/caminho/privado/chatcraft.env ps
docker compose --env-file C:/caminho/privado/chatcraft.env logs --tail 100 app proxy
```

Linux usa os mesmos comandos e argumentos, trocando o caminho do arquivo de ambiente, por exemplo `/etc/chatcraft/chatcraft.env`. O serviço `migrate` roda a mesma imagem do app como processo único com `--migrate` e a conexão do papel migrator; espere seu código de saída zero antes de atualizar/iniciar o app. Não execute múltiplos migrators simultaneamente. Reinícios normais não fazem migração automática. Para atualização, construa/baixe a imagem nova, tire o backup descrito abaixo, execute `migrate`, e só então recrie `app` (`docker compose ... up -d --no-deps app proxy`). Mantenha a imagem anterior até verificar saúde e logs.

`db` inicializa os papéis no primeiro uso do volume. O usuário bootstrap do PostgreSQL é dono do banco somente para bootstrap/recuperação. `chatcraft_migrator` é dono do schema e recebe privilégios padrão para objetos futuros. `chatcraft_runtime` não é dono, não pode criar schema/tabelas nem contornar RLS e recebe apenas uso do schema e DML nas tabelas/sequências existentes e futuras. Mudanças de grants devem passar por migração operacional, não por conceder superusuário ao app. **Atenção:** scripts de inicialização do Postgres só rodam com volume vazio; alterar passwords no arquivo de ambiente não altera roles já inicializados. Faça rotação com procedimento SQL autenticado e atualize os consumidores de forma coordenada.

## URLs, proxy e saúde

Configure `PUBLIC_HOST` como hostname sem esquema (por exemplo `chat.exemplo.com`) e cadastre `META_REDIRECT_URI` com a URL HTTPS exata que a implementação usar no OAuth. Configure as URLs correspondentes no painel Meta e confirme webhook, permissões e estado de publicação. Caddy obtém/renova certificado ACME e encaminha somente HTTP(S) ao serviço `app`. O Caddy tem IP fixo `172.30.0.2`; o alocador dinâmico do Docker fica restrito a `CHATCRAFT_DYNAMIC_RANGE=172.30.0.128/25`, para que o endereço do proxy não possa ser alocado ao banco. Mantenha `CHATCRAFT_SUBNET`, `CHATCRAFT_DYNAMIC_RANGE` e `CHATCRAFT_PROXY_IP` na mesma subnet, sem sobreposição com redes locais/VPN. Se trocar a subnet, ajuste também a faixa dinâmica e o IP fixo.

`/health/live` e `/health/ready` respondem somente na rede Docker/loopback do app; `/metrics` também não é encaminhado pelo proxy. A primeira indica processo vivo; a segunda deve refletir dependências necessárias, inclusive o banco. `docker compose ps` mostra estado de health; para inspecionar dentro da rede, use `docker compose exec app` ou `docker compose exec db pg_isready -h 127.0.0.1 -U chatcraft_runtime -d chatcraft`. Health checks não devem retornar credenciais nem dados do banco.

O app persiste ASP.NET Data Protection em `/var/chatcraft/keys`, montado no volume nomeado `chatcraft_data_protection_keys` no projeto padrão e compartilhado com o processo app. Faça backup protegido desse chaveiro junto com o banco: sem ele, cookies e dados cifrados com Data Protection podem deixar de ser legíveis após recuperação. Restrinja acesso ao volume e nunca o publique.

## Backup externo e restauração

O volume local não é backup. Envie dumps consistentes para armazenamento externo versionado e criptografado, com acesso separado da VPS, retenção definida e alerta para falhas. Instale `age` e um cliente do armazenamento externo (por exemplo, `rclone`) no host. Configure fora da VPS a identidade de leitura autorizada e a integração de upload; `AGE_RECIPIENT` é a chave pública de criptografia e não precisa ser secreta. A cópia criptografada é produzida pelo host sem gravar dump em claro em disco:

```bash
umask 077
set -euo pipefail
workdir="$(mktemp -d)"
cleanup() {
  rc=$?
  trap - EXIT
  if [ "$rc" -eq 0 ]; then
    rm -rf "$workdir"
  else
    printf 'Backup criptografado preservado em %s; confira os uploads antes de remover.\n' "$workdir" >&2
  fi
  exit "$rc"
}
trap cleanup EXIT
docker compose --env-file /etc/chatcraft/chatcraft.env up -d --wait db
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
dump="$workdir/chatcraft-${stamp}.dump.age"
keys="$workdir/chatcraft-keys-${stamp}.tgz.age"
docker compose --env-file /etc/chatcraft/chatcraft.env --profile ops run --rm -T backup | age -r "$AGE_RECIPIENT" > "$dump"
docker run --rm -v chatcraft_data_protection_keys:/keys:ro alpine tar -czf - -C /keys . | age -r "$AGE_RECIPIENT" > "$keys"
rclone copyto "$dump" "remote:chatcraft-backups/$(basename "$dump")"
rclone copyto "$keys" "remote:chatcraft-backups/$(basename "$keys")"
```

Agende esse procedimento e configure versionamento/retenção imutável no destino externo. `AGE_RECIPIENT` contém a chave pública; proteja a identidade privada de recuperação e a configuração do `rclone` separadamente, fora da VPS e do arquivo de ambiente. Confirme sucesso de ambos uploads antes de remover os arquivos locais. Os containers `backup` e `alpine` não publicam portas. Ajuste o nome do volume se o projeto Compose tiver outro nome. Não armazene arquivos de backup no repositório.

Teste periodicamente em host/projeto Compose isolado, com nome Docker, volumes, rede, senhas e destino distintos da produção. Crie `/etc/chatcraft/restore.env` a partir do modelo com senhas aleatórias exclusivas, `PUBLIC_HOST=restore.invalid`, `META_REDIRECT_URI=https://restore.invalid/oauth/callback`, `CHATCRAFT_SUBNET=172.31.0.0/24`, `CHATCRAFT_DYNAMIC_RANGE=172.31.0.128/25` e `CHATCRAFT_PROXY_IP=172.31.0.2`. Não use domínio, callback, credenciais ou segredos de produção. O overlay `deploy/compose.restore.yaml` torna a rede de saída interna e desabilita `Worker__Enabled`; use-o em todas as chamadas Compose desse ensaio. No host isolado, baixe e descriptografe uma cópia externa e inicie somente o banco:

```bash
umask 077
set -euo pipefail
workdir="$(mktemp -d)"
trap 'rm -rf "$workdir"' EXIT
stamp="YYYYMMDDTHHMMSSZ"
rclone copyto "remote:chatcraft-backups/chatcraft-${stamp}.dump.age" "$workdir/chatcraft-${stamp}.dump.age"
rclone copyto "remote:chatcraft-backups/chatcraft-keys-${stamp}.tgz.age" "$workdir/chatcraft-keys-${stamp}.tgz.age"
age -d -i /etc/chatcraft/backup-identity.txt -o "$workdir/restore.dump" "$workdir/chatcraft-${stamp}.dump.age"
docker compose -f compose.yaml -f deploy/compose.restore.yaml -p chatcraft-restore --env-file /etc/chatcraft/restore.env up -d --wait db
docker compose -f compose.yaml -f deploy/compose.restore.yaml -p chatcraft-restore --env-file /etc/chatcraft/restore.env exec -T db sh -ec 'PGPASSWORD="$CHATCRAFT_MIGRATOR_PASSWORD" pg_restore --host=127.0.0.1 --username=chatcraft_migrator --dbname=chatcraft --no-password --no-owner --no-acl --single-transaction --exit-on-error' < "$workdir/restore.dump"
docker compose -f compose.yaml -f deploy/compose.restore.yaml -p chatcraft-restore --env-file /etc/chatcraft/restore.env exec -T db sh -ec 'PGPASSWORD="$CHATCRAFT_MIGRATOR_PASSWORD" psql --no-password --host=127.0.0.1 --username=chatcraft_migrator --dbname=chatcraft -c '\''select migration_id from public."__EFMigrationsHistory" order by migration_id;'\'''
age -d -i /etc/chatcraft/backup-identity.txt -o "$workdir/restore-keys.tgz" "$workdir/chatcraft-keys-${stamp}.tgz.age"
docker volume create chatcraft-restore_data_protection_keys
docker run --rm -i -v chatcraft-restore_data_protection_keys:/keys alpine sh -ec 'install -d -m 0700 -o 10001 -g 10001 /keys; tar -xzf - -C /keys; chown -R 10001:10001 /keys; chmod 0700 /keys' < "$workdir/restore-keys.tgz"
gzip -t "$workdir/restore-keys.tgz"
docker run --rm -v chatcraft-restore_data_protection_keys:/keys:ro alpine sh -ec 'find /keys -maxdepth 1 -type f -print'
```

O prefixo `-p chatcraft-restore` faz o Compose criar recursos separados, inclusive `chatcraft-restore_postgres_data` e `chatcraft-restore_data_protection_keys`. O override também bloqueia a saída de rede do app; não inicie `app`, `proxy` nem `migrate` durante o replay. O dump contém itens pendentes e um worker ativo poderia enviar mensagens pela Meta. Valide versão de migração, contagens/identificadores esperados, consistência das filas e integridade do arquivo de chaves com `gzip -t` e a listagem isolada. Associe os dois arquivos pelo mesmo timestamp do ciclo de backup. Quando o binário da aplicação oferecer um verificador de credenciais, valide uma credencial de teste representativa contra o chaveiro restaurado, com `Worker__Enabled=false` e a rede de saída interna desse overlay; o verificador deve informar apenas sucesso/falha e não imprimir texto descriptografado. Até esse verificador existir, confirme integridade do arquivo e permissões do volume, sem iniciar o app. Registre data, versão do app/schema, duração, resultado e lacunas sem incluir tokens, dados pessoais ou credenciais. Nunca restaure diretamente por cima da produção como teste. Em falha de upload, os arquivos criptografados ficam no diretório privado temporário informado pelo comando; inspecione o estado do destino antes de removê-los. Remova os arquivos temporários e o projeto isolado após guardar a evidência sanitizada.

O ensaio local desta versão comprovou backup e restauração somente com dados sintéticos. Isso não é evidência de recuperação de uma cópia de produção; nenhum dump ou dado produtivo foi incluído no ensaio ou nesta documentação.

## Limites e operação segura

- Compose fornece persistência local e reinício de container, mas não HA, failover, atualização sem interrupção, rotação automática de segredo, backup externo ou monitoramento por si só. Automatize backup/alerta na plataforma escolhida e ensaie recuperação.
- A rede privada não substitui firewall do host: publique apenas TCP 80/443 do proxy. Não publique portas do app ou banco. Proteja SSH e atualize SO, Docker e imagens base com rotina própria.
- Logs vão para stdout/stderr via driver padrão. Consulte `docker compose logs`; encaminhe-os para armazenamento/alerta externo com retenção e redaction apropriados. Use IDs de correlação sem tokens ou conteúdo de DM.
- App Secret, token de verificação, senhas de banco/operador e credenciais Meta devem ser valores diferentes e ficar fora da imagem, Git, logs e tickets. O arquivo de ambiente é uma solução inicial; em produção, prefira secrets manager e rotação ensaiada.
- Não ofereça o ambiente a clientes externos antes dos requisitos Meta de Live, Advanced Access, revisão/verificação aplicáveis e teste de isolamento/recuperação.

## Testes

Rode os testes unitários sem serviços externos com:

```sh
dotnet test ChatCraft.slnx
```

Os testes de fila são opt-in por `CHATCRAFT_QUEUE_TEST_DB` e usam um banco dedicado em loopback chamado `chatcraft_e2e`. Os testes do fluxo completo são opt-in por `CHATCRAFT_FLOW_TEST_DB` e usam `chatcraft_flow_e2e`, um banco descartável em loopback. Configure essas variáveis apenas no processo de teste, com credenciais de teste e bancos isolados; nunca aponte para a base operacional. Exemplo de execução após criar os bancos:

```sh
CHATCRAFT_QUEUE_TEST_DB='Host=127.0.0.1;Database=chatcraft_e2e;Username=<test-user>;Password=<test-password>' dotnet test ChatCraft.slnx
CHATCRAFT_FLOW_TEST_DB='Host=127.0.0.1;Database=chatcraft_flow_e2e;Username=<test-user>;Password=<test-password>' dotnet test ChatCraft.slnx
```

Quick replies ainda não estão implementadas/validadas. Até o contrato do worker ser fechado, o caminho provisório é uma instrução textual explícita na DM inicial pedindo a resposta `QUERO` nessa mesma conversa. Não dependa de botão interativo; a confirmação final da interação depende do contrato do worker.

## Diagnóstico

```sh
docker compose --env-file /caminho/privado/chatcraft.env ps
docker compose --env-file /caminho/privado/chatcraft.env logs --since 15m app db proxy
docker compose --env-file /caminho/privado/chatcraft.env exec db pg_isready -h 127.0.0.1 -U chatcraft_runtime -d chatcraft
```

Se a migração falhar, não suba o novo app: guarde logs sanitizados, verifique conexão e espaço, corrija a causa e reexecute o comando one-shot. Se atualização de schema exigir rollback de dados, pare o app, restaure o dump e o chaveiro em ambiente isolado primeiro e siga um procedimento de recuperação revisado; não assuma que reverter a imagem reverte o schema.
