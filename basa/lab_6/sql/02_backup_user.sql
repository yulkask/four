-- Учётная запись для автоматического копирования.
-- Пароль только у учебной базы. В скрипт backup.sh он не вписан:
-- mysqldump читает его из файла /root/.backup.cnf внутри контейнера.

CREATE USER IF NOT EXISTS 'backup_user'@'localhost' IDENTIFIED BY 'backup';
ALTER USER 'backup_user'@'localhost' IDENTIFIED BY 'backup';
GRANT SELECT, SHOW VIEW, TRIGGER, EVENT, LOCK TABLES, PROCESS
    ON *.* TO 'backup_user'@'localhost';
FLUSH PRIVILEGES;
