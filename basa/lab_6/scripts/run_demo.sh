#!/bin/bash
# Лабораторная 6. Все пункты задания подряд.
# Запуск из любой папки: bash scripts/run_demo.sh
# Протокол пишется в results/demo_output.txt

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
mkdir -p backups backups/auto results

DB=lab6_db

section() {
    printf '\n======== %s ========\n' "$1"
}

mysql_exec() {
    docker exec -i "$DB" mysql --table "$@"
}

wait_db() {
    local i
    for i in $(seq 1 90); do
        if docker exec "$DB" mysqladmin ping -h 127.0.0.1 -uroot -proot --silent >/dev/null 2>&1; then
            return 0
        fi
        sleep 2
    done
    echo "MySQL не ответил за 3 минуты" >&2
    exit 1
}

dump_to() {
    local remote="$1"
    local host_path="$2"
    shift 2
    docker exec "$DB" mysqldump --result-file="$remote" "$@"
    docker cp "$DB:$remote" "$host_path" >/dev/null
}

excerpt_table() {
    local file="$1"
    local table="$2"
    python3 - "$file" "$table" <<'PY'
import sys
path, table = sys.argv[1], sys.argv[2]
text = open(path, encoding="utf-8", errors="replace").read()
marker = f"DROP TABLE IF EXISTS `{table}`"
start = text.find(marker)
if start < 0:
    sys.exit(f"нет {marker} в {path}")
end = text.find("UNLOCK TABLES", start)
print(text[start:end + len("UNLOCK TABLES;")])
PY
}

docker compose up -d
wait_db

# Пароль root не передаётся в командах mysql/mysqldump.
docker exec "$DB" bash -c 'umask 077; cat > /root/.my.cnf << EOF
[client]
user=root
password=root
EOF
cat > /root/.backup.cnf << EOF
[client]
user=backup_user
password=backup
EOF
chmod 600 /root/.my.cnf /root/.backup.cnf'

docker exec -i "$DB" mysql < sql/02_backup_user.sql
docker exec -i "$DB" mysql < sql/01_schema.sql

STAMP="$(docker exec "$DB" date +"%Y.%m.%d.%H.%M")"
FULL="backups/music_${STAMP}.sql"

{
section "1. Данные базы music"
mysql_exec music -e "SELECT * FROM artist; SELECT * FROM album; SELECT * FROM track; SELECT * FROM played;"

section "2.1. Полный дамп одной базы: music_${STAMP}.sql"
dump_to "/tmp/music_${STAMP}.sql" "$FULL" music
echo "Файл: $FULL"
echo
echo "--- начало файла (комментарии и версия) ---"
sed -n '1,20p' "$FULL"
echo
echo "--- таблица artist целиком: DROP, CREATE, LOCK, INSERT, UNLOCK ---"
excerpt_table "$FULL" artist
echo
echo "--- условные комментарии /*! ... */ ---"
grep -n '\/\*!' "$FULL" | head -n 15 || true

section "2.2. Дамп всех баз"
dump_to /tmp/all_databases.sql backups/all_databases.sql --all-databases
echo "Файл: backups/all_databases.sql"

section "2.3. Дамп таблиц artist и album"
dump_to /tmp/artist_album.sql backups/artist_album.sql music artist album
echo "Файл: backups/artist_album.sql"
echo "Таблицы в дампе:"
grep -n 'CREATE TABLE' backups/artist_album.sql

section "2.4. Дамп artist с условием WHERE (имя на N)"
dump_to /tmp/artist_N.sql backups/artist_N.sql music artist --where="artist_name LIKE 'N%'"
echo "Файл: backups/artist_N.sql"
grep -n -E 'INSERT INTO|WHERE' backups/artist_N.sql

section "2.5. Дамп только структуры"
dump_to /tmp/music_schema.sql backups/music_schema.sql --no-data music
echo "Файл: backups/music_schema.sql"
echo
echo "Размеры, байты:"
wc -c "$FULL" backups/music_schema.sql backups/artist_album.sql backups/artist_N.sql backups/all_databases.sql

section "2.6. Дамп с --add-drop-table --extended-insert --disable-keys"
dump_to /tmp/music_options.sql backups/music_options.sql \
    --add-drop-table --extended-insert --disable-keys music
echo "Файл: backups/music_options.sql"
echo
echo "--- DISABLE KEYS / ENABLE KEYS (ключ --disable-keys) ---"
grep -n -E 'DISABLE KEYS|ENABLE KEYS' backups/music_options.sql
echo
echo "--- одна многострочная вставка (ключ --extended-insert) ---"
grep -n 'INSERT INTO `artist`' backups/music_options.sql
echo
echo "--- DROP TABLE (ключ --add-drop-table) ---"
grep -n 'DROP TABLE' backups/music_options.sql

section "3.1. Удаление played и восстановление из полного дампа"
mysql_exec -e "USE music; DROP TABLE played; SHOW TABLES;"
docker exec -i "$DB" mysql music < "$FULL"
echo "После восстановления:"
mysql_exec music -e "SHOW TABLES; SELECT * FROM played;"

section "3.2. Восстановление в новую базу music_restore"
mysql_exec -e "DROP DATABASE IF EXISTS music_restore; CREATE DATABASE music_restore CHARACTER SET utf8mb4;"
docker exec -i "$DB" mysql music_restore < "$FULL"
mysql_exec -e "
SELECT table_schema, table_name, table_rows
FROM information_schema.tables
WHERE table_schema IN ('music', 'music_restore')
ORDER BY table_schema, table_name;"
mysql_exec music_restore -e "SELECT * FROM artist; SELECT COUNT(*) AS played_rows FROM played;"

section "3.3. Дамп с --databases и восстановление без имени базы"
dump_to /tmp/music_with_db.sql backups/music_with_db.sql --databases music
echo "--- заголовок дампа: база указана внутри файла ---"
grep -n -E 'CREATE DATABASE|USE `' backups/music_with_db.sql
mysql_exec -e "DROP DATABASE music;"
echo "Базы после DROP DATABASE music:"
mysql_exec -e "SHOW DATABASES LIKE 'music%';"
docker exec -i "$DB" mysql < backups/music_with_db.sql
echo "Базы и строки после mysql < music_with_db.sql (имя базы в команде не указано):"
mysql_exec -e "SHOW DATABASES LIKE 'music%';"
mysql_exec music -e "SELECT artist_id, artist_name FROM artist;"

section "3.4. Изменение строки и возврат значения из дампа"
mysql_exec music -e "UPDATE artist SET artist_name = 'TEMP NAME' WHERE artist_id = 1; SELECT artist_id, artist_name FROM artist;"
docker exec -i "$DB" mysql music < "$FULL"
echo "После повторной загрузки полного дампа:"
mysql_exec music -e "SELECT artist_id, artist_name FROM artist;"

section "4. CHECK TABLE и REPAIR TABLE"
mysql_exec music -e "CHECK TABLE artist, album, track, played; REPAIR TABLE artist, album, track, played;"

section "5. Автоматическое копирование"
docker exec "$DB" bash -c 'touch -d "10 days ago" /backup/mysql/mysql_old.sql.gz; ls -l /backup/mysql'
echo "Запуск /opt/lab/backup.sh"
docker exec "$DB" /opt/lab/backup.sh
echo "Каталог после скрипта (файл старше 7 суток удалён):"
docker exec "$DB" bash -c 'ls -l /backup/mysql'
echo
echo "Строка расписания:"
cat scripts/crontab.example

section "Итог"
echo "Полный дамп: $FULL"
ls -l backups/*.sql backups/auto/*.sql.gz
} 2> results/demo_errors.txt | tee results/demo_output.txt
