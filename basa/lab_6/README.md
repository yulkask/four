# Лабораторная 6. Резервное копирование и восстановление в MySQL

`music` (исполнители, альбомы, треки, прослушивания) снимается логическим дампом `mysqldump`, восстанавливается клиентом `mysql`, проверяется командами `CHECK TABLE` и `REPAIR TABLE`. Таблицы созданы как MyISAM: для этого движка `REPAIR TABLE` выполняет восстановление индексов. Автоматическое копирование делает `scripts/backup.sh`.

## Запуск

```bash
bash scripts/run_demo.sh    # из папки lab_6
```

Скрипт поднимает стенд, заново создаёт базу и проходит все пункты задания. Повторный прогон с чистым томом: `docker compose down -v && bash scripts/run_demo.sh`.

| Что | Адрес |
|---|---|
| MySQL | `localhost:3310`, пользователь `root` / `root`, БД `music` |
| phpMyAdmin | http://localhost:8083 |
| Пользователь копирования | `backup_user` / `backup`, только внутри контейнера |

Пароль в команды и в `scripts/backup.sh` не подставляется. В контейнере лежат два файла с правами `600`: `/root/.my.cnf` для root и `/root/.backup.cnf` для `backup_user`.

Протокол прогона: `results/demo_output.txt`.


