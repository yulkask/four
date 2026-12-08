#!/bin/bash
# Автоматическое резервное копирование всех баз MySQL.
# Пароль не хранится в этом файле: его читает mysqldump из файла
# конфигурации клиента (по умолчанию /root/.backup.cnf, права 600).
#
# Запуск по расписанию — cron на сервере, где установлен mysqldump.
# Пример строки crontab (каждый день в 02:30):
#   30 2 * * * /opt/lab/backup.sh >> /backup/mysql/backup.log 2>&1
#
# Старые копии удаляет find: файл *.sql.gz старше 7 суток.

set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backup/mysql}"
DATE=$(date +"%Y.%m.%d.%H.%M")
DEFAULTS="${MYSQL_DEFAULTS_FILE:-/root/.backup.cnf}"

if [[ ! -f "$DEFAULTS" ]]; then
    echo "Нет файла с учётными данными: $DEFAULTS" >&2
    exit 1
fi

mkdir -p "$BACKUP_DIR"
OUT="$BACKUP_DIR/mysql_$DATE.sql.gz"

mysqldump --defaults-extra-file="$DEFAULTS" --all-databases | gzip > "$OUT"
find "$BACKUP_DIR" -type f -name "*.sql.gz" -mtime +7 -delete

echo "Сохранено: $OUT"
