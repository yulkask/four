# Лабораторная 7. Секционирование таблиц в MySQL

Учебная база `partition_lab`: RANGE (`catalogs`, `t1`), LIST (`products`, `users`), HASH (`tbl`) и KEY (`tbl_key`). Управление разделами — `ADD`, `DROP`, `TRUNCATE`, `REORGANIZE`, `EXCHANGE`. Ограничения InnoDB проверяются отдельными командами, которые сервер отклоняет.

## Запуск

```bash
bash scripts/run_demo.sh    # из папки lab_7
```

Скрипт поднимает стенд, заново создаёт базу и проходит все пункты. Повторный прогон: `docker compose down -v && bash scripts/run_demo.sh`.

| Что | Адрес |
|---|---|
| MySQL 8.0 | `localhost:3311`, база `partition_lab` |
| phpMyAdmin | http://localhost:8084 |

Протокол прогона: `results/demo_output.txt`. Определения таблиц, которые сервер принимает: `sql/01_schema.sql`.

`ASCII()` в MySQL 8.0 нельзя писать прямо в `PARTITION BY` (ошибка 1564). В `users` код буквы считается хранимым столбцом `surname_code`, а столбец `surname` имеет кодировку cp1251: только тогда `ASCII()` даёт 192–223, как в задании. В utf8mb4 у заглавных русских букв первый байт один и тот же, 208.
