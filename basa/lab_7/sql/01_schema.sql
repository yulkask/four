-- Лабораторная 7. Учебная база partition_lab.
-- Здесь только определения, которые сервер MySQL 8.0 принимает.
-- Ошибочные эксперименты (нет раздела, первичный ключ, внешний ключ,
-- FULLTEXT, ASCII() прямо в PARTITION BY) выполняет scripts/run_demo.sh.

DROP DATABASE IF EXISTS partition_lab;
CREATE DATABASE partition_lab CHARACTER SET utf8mb4;
USE partition_lab;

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

CREATE TABLE t1 (
    id INT NOT NULL,
    fio VARCHAR(100) NOT NULL,
    putdate DATE NOT NULL,
    PRIMARY KEY (id, putdate)
) ENGINE=InnoDB
PARTITION BY RANGE (YEAR(putdate)) (
    PARTITION year0 VALUES LESS THAN (1981),
    PARTITION year1 VALUES LESS THAN (2001),
    PARTITION year2 VALUES LESS THAN MAXVALUE
);

CREATE TABLE products (
    id_product INT NOT NULL,
    name VARCHAR(100) NOT NULL,
    price DECIMAL(10,2) NOT NULL,
    id_catalog INT NOT NULL,
    PRIMARY KEY (id_product, id_catalog)
) ENGINE=InnoDB
PARTITION BY LIST (id_catalog) (
    PARTITION first  VALUES IN (1, 2, 4),
    PARTITION second VALUES IN (3, 5, 8),
    PARTITION third  VALUES IN (6, 7, 9, 10)
);

-- ASCII() нельзя писать прямо в PARTITION BY (ошибка 1564).
-- Код буквы считается в хранимом столбце, раздел строится по нему.
-- cp1251 нужен, чтобы ASCII() дал коды 192–223, как в задании:
-- в utf8mb4 у кириллицы первый байт 208 или 209.
CREATE TABLE users (
    id_user INT NOT NULL,
    surname VARCHAR(30) CHARACTER SET cp1251 COLLATE cp1251_general_ci NOT NULL,
    name VARCHAR(30) NOT NULL,
    patronymic VARCHAR(30),
    phone VARCHAR(20),
    email VARCHAR(100),
    url VARCHAR(200),
    status ENUM('active','passive','lock','gold') DEFAULT 'active',
    surname_code INT AS (ASCII(surname)) STORED,
    PRIMARY KEY (id_user, surname, surname_code)
) ENGINE=InnoDB
PARTITION BY LIST (surname_code) (
    PARTITION a_l VALUES IN (192,193,194,195,196,197,168,198,199,200,
                             201,202,203),
    PARTITION m_ya VALUES IN (204,205,206,207,208,209,210,211,212,213,
                              214,215,216,217,218,219,220,221,222,223,
                              NULL)
);

CREATE TABLE tbl (
    id INT NOT NULL,
    amount DECIMAL(7,2),
    tr_date DATE,
    PRIMARY KEY (id, tr_date)
) ENGINE=InnoDB
PARTITION BY HASH (MONTH(tr_date))
PARTITIONS 6;

CREATE TABLE tbl_key (
    id INT NOT NULL,
    value VARCHAR(100),
    PRIMARY KEY (id)
) ENGINE=InnoDB
PARTITION BY KEY (id)
PARTITIONS 4;
