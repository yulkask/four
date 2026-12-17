#!/bin/bash
# Лабораторная 7. Все пункты задания подряд.
# Запуск из любой папки: bash scripts/run_demo.sh
# Протокол пишется в results/demo_output.txt

set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
mkdir -p results

DB=lab7_db

section() {
    printf '\n======== %s ========\n' "$1"
}

mysql_exec() {
    docker exec -i "$DB" mysql --table --default-character-set=utf8mb4 "$@"
}

try_exec() {
    set +e
    docker exec -i "$DB" mysql --table --default-character-set=utf8mb4 "$@"
    local code=$?
    set -e
    echo "код возврата mysql: $code"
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

docker compose up -d
wait_db

docker exec "$DB" bash -c 'umask 077; cat > /root/.my.cnf << EOF
[client]
user=root
password=root
EOF
chmod 600 /root/.my.cnf'

section "1.1. Версия и плагин partition"
mysql_exec -e "SELECT VERSION(); SHOW PLUGINS;"

section "1.2–1.3. База partition_lab, разделов ещё нет"
mysql_exec < sql/01_schema.sql
mysql_exec partition_lab -e "SHOW TABLES; SELECT PARTITION_NAME, TABLE_NAME FROM information_schema.PARTITIONS WHERE TABLE_SCHEMA = 'partition_lab';"

section "2.1. Данные catalogs (три раздела и MAXVALUE — определение в sql/01_schema.sql)"
mysql_exec partition_lab -e "
INSERT INTO catalogs (name) VALUES
    ('Процессоры'),
    ('Материнские платы'),
    ('Видеоадаптеры'),
    ('Жесткие диски'),
    ('Оперативная память'),
    ('Периферия'),
    ('Карты оплаты'),
    ('Сетевое оборудование');
SELECT * FROM catalogs;
"

section "2.2. Распределение по разделам и отсечение"
mysql_exec partition_lab -e "
SELECT * FROM catalogs PARTITION (p0);
SELECT * FROM catalogs PARTITION (p1);
SELECT * FROM catalogs PARTITION (p2);
SELECT * FROM catalogs PARTITION (p3);
EXPLAIN SELECT * FROM catalogs WHERE id_catalog = 5;
ANALYZE TABLE catalogs;
SELECT PARTITION_NAME, PARTITION_METHOD, PARTITION_EXPRESSION, PARTITION_DESCRIPTION, TABLE_ROWS
FROM information_schema.PARTITIONS
WHERE TABLE_SCHEMA = 'partition_lab' AND TABLE_NAME = 'catalogs';
"

section "2.3. Вставка id_catalog = 10 в таблицу без подходящего раздела"
echo "Сначала таблица как в п. 2.1: последний раздел p2 < 10, MAXVALUE нет."
mysql_exec partition_lab -e "DROP TABLE catalogs;"
mysql_exec partition_lab -e "
CREATE TABLE catalogs (
    id_catalog INT NOT NULL AUTO_INCREMENT,
    name VARCHAR(100) NOT NULL,
    PRIMARY KEY (id_catalog)
) ENGINE=InnoDB
PARTITION BY RANGE (id_catalog) (
    PARTITION p0 VALUES LESS THAN (4),
    PARTITION p1 VALUES LESS THAN (7),
    PARTITION p2 VALUES LESS THAN (10)
);
INSERT INTO catalogs (name) VALUES
    ('Процессоры'), ('Материнские платы'), ('Видеоадаптеры'),
    ('Жесткие диски'), ('Оперативная память'), ('Периферия'),
    ('Карты оплаты'), ('Сетевое оборудование');
"
try_exec partition_lab -e "INSERT INTO catalogs VALUES (10, 'Программное обеспечение');"

section "2.4. Пересоздание с MAXVALUE, значение 10 попадает в p3"
mysql_exec partition_lab -e "DROP TABLE catalogs;"
mysql_exec partition_lab -e "
CREATE TABLE catalogs (
    id_catalog INT NOT NULL AUTO_INCREMENT,
    name VARCHAR(100) NOT NULL,
    PRIMARY KEY (id_catalog)
) ENGINE=InnoDB
PARTITION BY RANGE (id_catalog) (
    PARTITION p0 VALUES LESS THAN (4),
    PARTITION p1 VALUES LESS THAN (7),
    PARTITION p2 VALUES LESS THAN (10),
    PARTITION p3 VALUES LESS THAN MAXVALUE
);
INSERT INTO catalogs (name) VALUES
    ('Процессоры'), ('Материнские платы'), ('Видеоадаптеры'),
    ('Жесткие диски'), ('Оперативная память'), ('Периферия'),
    ('Карты оплаты'), ('Сетевое оборудование');
INSERT INTO catalogs VALUES (10, 'Программное обеспечение');
SELECT * FROM catalogs PARTITION (p3);
"

section "2.5. RANGE по YEAR(putdate)"
mysql_exec partition_lab -e "
INSERT INTO t1 VALUES
    (1, 'Тимирязев В.К.', '1972-12-02'),
    (2, 'Малышев Ю.Г.', '1976-06-24'),
    (3, 'Абрамов К.Т.', '1968-10-24'),
    (4, 'Ганюшкин В.В.', '1986-12-07');
SELECT * FROM t1 PARTITION (year0);
SELECT * FROM t1 PARTITION (year1);
SELECT * FROM t1 PARTITION (year2);
"

section "2.6. Первичный ключ без столбца секционирования"
try_exec partition_lab -e "
CREATE TABLE t2_bad (
    id INT NOT NULL,
    putdate DATE NOT NULL,
    PRIMARY KEY (id)
) ENGINE=InnoDB
PARTITION BY RANGE (YEAR(putdate)) (
    PARTITION y0 VALUES LESS THAN MAXVALUE
);
"

section "3.1. LIST по id_catalog"
mysql_exec partition_lab -e "
INSERT INTO products VALUES
    (1, 'CPU Intel Core i7', 35000.00, 1),
    (2, 'Плата ASUS', 15000.00, 2),
    (3, 'Видеокарта NVIDIA', 80000.00, 3),
    (4, 'HDD 2 ТБ', 7000.00, 4),
    (5, 'ОЗУ DDR4', 6000.00, 5),
    (6, 'Мышь', 1500.00, 6),
    (7, 'Клавиатура', 2500.00, 7),
    (8, 'Коммутатор', 12000.00, 8);
SELECT * FROM products PARTITION (first);
SELECT * FROM products PARTITION (second);
SELECT * FROM products PARTITION (third);
"

section "3.2. LIST по ASCII: прямой вызов запрещён"
try_exec partition_lab -e "
CREATE TABLE users_ascii_direct (
    id_user INT NOT NULL,
    surname VARCHAR(30) NOT NULL,
    name VARCHAR(30) NOT NULL,
    PRIMARY KEY (id_user, surname)
) ENGINE=InnoDB
PARTITION BY LIST (ASCII(surname)) (
    PARTITION a_l VALUES IN (192,193,194,195,196,197,168,198,199,200,201,202,203),
    PARTITION m_ya VALUES IN (204,205,206,207,208,209,210,211,212,213,214,215,216,217,218,219,220,221,222,223, NULL)
);
"

section "3.2. Что ASCII() видит в utf8mb4 и в cp1251"
mysql_exec partition_lab -e "
SELECT ASCII('А') AS a_utf8, ASCII('Л') AS l_utf8, ASCII('М') AS m_utf8, ASCII('Я') AS ya_utf8,
       ASCII('') AS empty_code, ASCII(NULL) AS null_code,
       HEX('А') AS hex_a, ORD('А') AS ord_a, ORD('М') AS ord_m, ORD('Я') AS ord_ya;
SELECT ASCII(CONVERT('А' USING cp1251)) AS a_cp,
       ASCII(CONVERT('Л' USING cp1251)) AS l_cp,
       ASCII(CONVERT('М' USING cp1251)) AS m_cp,
       ASCII(CONVERT('Я' USING cp1251)) AS ya_cp,
       ASCII(CONVERT('Ё' USING cp1251)) AS yo_cp;
"

section "3.2. Рабочая таблица users (хранимый код буквы, cp1251)"
mysql_exec partition_lab -e "
INSERT INTO users (id_user, surname, name, status) VALUES
    (1, 'Абрамов', 'Кирилл', 'active'),
    (2, 'Ганюшкин', 'Виктор', 'passive'),
    (3, 'Ёлкин', 'Пётр', 'gold'),
    (4, 'Малышев', 'Юрий', 'active'),
    (5, 'Тимирязев', 'Василий', 'lock'),
    (6, 'Яковлев', 'Игорь', 'active');
SELECT * FROM users PARTITION (a_l);
SELECT * FROM users PARTITION (m_ya);
"

section "3.2. Пустая фамилия"
try_exec partition_lab -e "INSERT INTO users (id_user, surname, name) VALUES (7, '', 'Без фамилии');"

section "4.1. HASH по месяцу"
mysql_exec partition_lab -e "
INSERT INTO tbl VALUES
    (1, 100.00, '2026-01-15'),
    (2, 200.00, '2026-02-15'),
    (3, 300.00, '2026-03-15'),
    (4, 400.00, '2026-04-15'),
    (5, 500.00, '2026-05-15'),
    (6, 600.00, '2026-06-15');
ANALYZE TABLE tbl;
SELECT PARTITION_NAME, TABLE_ROWS
FROM information_schema.PARTITIONS
WHERE TABLE_SCHEMA = 'partition_lab' AND TABLE_NAME = 'tbl'
ORDER BY PARTITION_ORDINAL_POSITION;
SELECT PARTITION_NAME, TABLE_ROWS FROM (
    SELECT 'p0' AS PARTITION_NAME, COUNT(*) AS TABLE_ROWS FROM tbl PARTITION (p0)
    UNION ALL SELECT 'p1', COUNT(*) FROM tbl PARTITION (p1)
    UNION ALL SELECT 'p2', COUNT(*) FROM tbl PARTITION (p2)
    UNION ALL SELECT 'p3', COUNT(*) FROM tbl PARTITION (p3)
    UNION ALL SELECT 'p4', COUNT(*) FROM tbl PARTITION (p4)
    UNION ALL SELECT 'p5', COUNT(*) FROM tbl PARTITION (p5)
) c;
"

section "4.2. KEY по первичному ключу, 24 строки"
mysql_exec partition_lab -e "
INSERT INTO tbl_key (id, value)
WITH RECURSIVE seq AS (
    SELECT 1 AS n
    UNION ALL
    SELECT n + 1 FROM seq WHERE n < 24
)
SELECT n, CONCAT('строка ', n) FROM seq;
ANALYZE TABLE tbl_key;
SELECT PARTITION_NAME, TABLE_ROWS
FROM information_schema.PARTITIONS
WHERE TABLE_SCHEMA = 'partition_lab' AND TABLE_NAME = 'tbl_key'
ORDER BY PARTITION_ORDINAL_POSITION;
"

section "5. Управление разделами на catalogs без MAXVALUE"
mysql_exec partition_lab -e "DROP TABLE catalogs;"
mysql_exec partition_lab -e "
CREATE TABLE catalogs (
    id_catalog INT NOT NULL AUTO_INCREMENT,
    name VARCHAR(100) NOT NULL,
    PRIMARY KEY (id_catalog)
) ENGINE=InnoDB
PARTITION BY RANGE (id_catalog) (
    PARTITION p0 VALUES LESS THAN (4),
    PARTITION p1 VALUES LESS THAN (7),
    PARTITION p2 VALUES LESS THAN (10)
);
INSERT INTO catalogs (name) VALUES
    ('Процессоры'), ('Материнские платы'), ('Видеоадаптеры'),
    ('Жесткие диски'), ('Оперативная память'), ('Периферия'),
    ('Карты оплаты'), ('Сетевое оборудование');
ALTER TABLE catalogs ADD PARTITION (PARTITION p3 VALUES LESS THAN (13));
INSERT INTO catalogs VALUES (11, 'Монитор'), (12, 'Корпус');
SELECT * FROM catalogs PARTITION (p3);
ALTER TABLE catalogs DROP PARTITION p3;
SELECT * FROM catalogs;
SELECT COUNT(*) AS id_11_left FROM catalogs WHERE id_catalog IN (11, 12);
ALTER TABLE catalogs TRUNCATE PARTITION p0;
SELECT * FROM catalogs PARTITION (p0);
SELECT id_catalog, name FROM catalogs ORDER BY id_catalog;
ALTER TABLE catalogs REORGANIZE PARTITION p0, p1 INTO (
    PARTITION p0_1 VALUES LESS THAN (7)
);
ANALYZE TABLE catalogs;
SELECT PARTITION_NAME, PARTITION_DESCRIPTION, TABLE_ROWS
FROM information_schema.PARTITIONS
WHERE TABLE_SCHEMA = 'partition_lab' AND TABLE_NAME = 'catalogs';
SELECT * FROM catalogs;
"

section "5.5. EXCHANGE PARTITION"
try_exec partition_lab -e "
CREATE TABLE catalogs_exchange LIKE catalogs;
ALTER TABLE catalogs_exchange REMOVE PARTITIONING;
INSERT INTO catalogs_exchange VALUES (1, 'Обмен');
ALTER TABLE catalogs EXCHANGE PARTITION p2 WITH TABLE catalogs_exchange;
"
mysql_exec partition_lab -e "
DELETE FROM catalogs_exchange;
INSERT INTO catalogs_exchange VALUES (9, 'Обмен');
ALTER TABLE catalogs EXCHANGE PARTITION p2 WITH TABLE catalogs_exchange;
SELECT 'catalogs' AS src, id_catalog, name FROM catalogs
UNION ALL
SELECT 'exchange', id_catalog, name FROM catalogs_exchange
ORDER BY src, id_catalog;
"

section "6. Файлы .ibd"
docker exec "$DB" bash -c 'ls -la /var/lib/mysql/partition_lab | grep -E "ibd|frm|MYD|MYI|par" || true'

section "7.1. Внешний ключ на секционированной таблице"
try_exec partition_lab -e "
CREATE TABLE parent (id INT PRIMARY KEY) ENGINE=InnoDB;
CREATE TABLE child (
    id INT PRIMARY KEY,
    parent_id INT,
    FOREIGN KEY (parent_id) REFERENCES parent(id)
) ENGINE=InnoDB
PARTITION BY HASH(id) PARTITIONS 4;
"

section "7.2. FULLTEXT на секционированной таблице"
try_exec partition_lab -e "
CREATE TABLE ft (
    id INT PRIMARY KEY,
    body TEXT NOT NULL,
    FULLTEXT (body)
) ENGINE=InnoDB
PARTITION BY HASH(id) PARTITIONS 4;
"

section "7.3. Повтор ограничения первичного ключа"
try_exec partition_lab -e "
CREATE TABLE t2_bad_again (
    id INT NOT NULL,
    putdate DATE NOT NULL,
    PRIMARY KEY (id)
) ENGINE=InnoDB
PARTITION BY RANGE (YEAR(putdate)) (
    PARTITION y0 VALUES LESS THAN MAXVALUE
);
"

section "8. SUBSTRING в выражении секционирования"
try_exec partition_lab -e "
CREATE TABLE sub_bad (
    id INT NOT NULL,
    fio VARCHAR(100) NOT NULL,
    PRIMARY KEY (id, fio)
) ENGINE=InnoDB
PARTITION BY LIST (ORD(SUBSTRING(fio, 1, 1))) (
    PARTITION p VALUES IN (1040)
);
"

section "Сводка разделов"
mysql_exec partition_lab -e "
SELECT TABLE_NAME, PARTITION_NAME, PARTITION_METHOD, PARTITION_EXPRESSION, PARTITION_DESCRIPTION, TABLE_ROWS
FROM information_schema.PARTITIONS
WHERE TABLE_SCHEMA = 'partition_lab' AND PARTITION_NAME IS NOT NULL
ORDER BY TABLE_NAME, PARTITION_ORDINAL_POSITION;
"

echo
echo "Готово."
