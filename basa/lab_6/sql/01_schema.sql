-- Лабораторная 6. Учебная база music для резервного копирования.
-- Таблицы MyISAM: для них в задании выполняется REPAIR TABLE.

DROP DATABASE IF EXISTS music;
CREATE DATABASE music CHARACTER SET utf8mb4;
USE music;

CREATE TABLE artist (
    artist_id INT NOT NULL,
    artist_name VARCHAR(128),
    PRIMARY KEY (artist_id)
) ENGINE=MyISAM;

CREATE TABLE album (
    artist_id INT NOT NULL,
    album_id INT NOT NULL,
    album_name VARCHAR(128),
    PRIMARY KEY (artist_id, album_id)
) ENGINE=MyISAM;

CREATE TABLE track (
    artist_id INT NOT NULL,
    album_id INT NOT NULL,
    track_id INT NOT NULL,
    track_name VARCHAR(128),
    time TIME,
    PRIMARY KEY (artist_id, album_id, track_id)
) ENGINE=MyISAM;

CREATE TABLE played (
    artist_id INT NOT NULL,
    album_id INT NOT NULL,
    track_id INT NOT NULL,
    played DATETIME NOT NULL,
    PRIMARY KEY (artist_id, album_id, track_id, played)
) ENGINE=MyISAM;

INSERT INTO artist VALUES
    (1, 'New Order'),
    (2, 'Nick Cave & The Bad Seeds'),
    (3, 'Miles Davis');

INSERT INTO album VALUES
    (1, 1, 'Retro'),
    (2, 1, 'Let Love In'),
    (3, 1, 'Live Around The World');

INSERT INTO track VALUES
    (1, 1, 0, 'Blue Monday', '00:07:29'),
    (2, 1, 0, 'Do You Love Me?', '00:05:57'),
    (3, 1, 0, 'So What', '00:09:22');

INSERT INTO played VALUES
    (1, 1, 0, '2026-09-01 10:00:00'),
    (2, 1, 0, '2026-09-02 11:00:00');
