# Backup do banco real: gera backups/controle_financeiro_AAAAMMDD_HHMMSS.dump (formato custom do pg_dump).
# Restaurar (sobrescreve o banco — confira antes):
#   docker cp backups\<arquivo>.dump controle-financeiro:/tmp/r.dump
#   docker exec controle-financeiro pg_restore -U financeiro -d controle_financeiro --clean --if-exists /tmp/r.dump
$ErrorActionPreference = 'Stop'
$container = 'controle-financeiro'
$dir = Join-Path $PSScriptRoot 'backups'
New-Item -ItemType Directory -Force $dir | Out-Null
$arquivo = Join-Path $dir ("controle_financeiro_{0}.dump" -f (Get-Date -Format 'yyyyMMdd_HHmmss'))
docker exec $container pg_dump -U financeiro -d controle_financeiro -Fc -f /tmp/backup.dump
docker cp "${container}:/tmp/backup.dump" $arquivo
docker exec $container rm /tmp/backup.dump
"Backup salvo em $arquivo"
