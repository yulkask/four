#!/usr/bin/env python3
"""Прогон трёх заданий семинара по локальному UDP. Запускать из папки семинар_11."""

import os
import shutil
import socket
import struct
import subprocess
import sys
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent
WORK = ROOT / "проверка_файлы"
PAGE_PORT = 6911
GEN_PORT = 6912
RESUME_PORT = 6913


class TftpError(Exception):
    pass


def tftp_get(port: int, name: str, timeout: float = 3.0) -> bytes:
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.settimeout(timeout)
    request = struct.pack("!H", 1) + name.encode() + b"\x00octet\x00"
    sock.sendto(request, ("127.0.0.1", port))
    chunks = []
    peer = None
    while True:
        packet, addr = sock.recvfrom(4096)
        opcode = struct.unpack("!H", packet[:2])[0]
        if opcode == 5:
            message = packet[4:].split(b"\x00", 1)[0].decode()
            raise TftpError(message)
        if opcode != 3:
            raise TftpError(f"неожиданный код {opcode}")
        block = struct.unpack("!H", packet[2:4])[0]
        payload = packet[4:]
        peer = addr if peer is None else peer
        chunks.append(payload)
        sock.sendto(struct.pack("!HH", 4, block), peer)
        if len(payload) < 512:
            return b"".join(chunks)


def lcg_number(seed: int, index: int, low: int, high: int) -> int:
    span = high - low + 1
    state = seed & 0xFFFFFFFF
    steps = index + 1
    mul, add = 1, 0
    step_mul, step_add = 1664525, 1013904223
    mask = 0xFFFFFFFF
    while steps:
        if steps & 1:
            add = (add * step_mul + step_add) & mask
            mul = (mul * step_mul) & mask
        step_add = (step_add * step_mul + step_add) & mask
        step_mul = (step_mul * step_mul) & mask
        steps >>= 1
    state = (mul * state + add) & mask
    if span == 1 << 32:
        value = state if state < 2**31 else state - 2**32
    else:
        value = low + state % span
    return value


def start(project: str, args: list[str]) -> subprocess.Popen:
    proc = subprocess.Popen(
        ["dotnet", "run", "--no-build", "--project", str(ROOT / project), "--", *args],
        cwd=ROOT,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    ready = threading.Event()

    def drain() -> None:
        assert proc.stdout is not None
        for line in proc.stdout:
            sys.stdout.write(f"[{project}] {line}")
            if "Слушаю" in line:
                ready.set()

    threading.Thread(target=drain, daemon=True).start()
    if not ready.wait(30):
        proc.kill()
        raise SystemExit(f"{project} не запустился")
    return proc


def client(*args: str) -> int:
    result = subprocess.run(
        ["dotnet", "run", "--no-build", "--project", str(ROOT / "клиент_докачки"), "--", *args],
        cwd=ROOT,
    )
    return result.returncode


def expect(condition: bool, text: str) -> None:
    if not condition:
        raise SystemExit("ПРОВЕРКА НЕ ПРОШЛА: " + text)
    print("ok:", text)


def main() -> None:
    if WORK.exists():
        shutil.rmtree(WORK)
    page_root = WORK / "страницы"
    resume_root = WORK / "сервер"
    local_root = WORK / "клиент"
    page_root.mkdir(parents=True)
    resume_root.mkdir(parents=True)
    local_root.mkdir(parents=True)

    payload = bytes(i % 256 for i in range(250))
    (page_root / "data.bin").write_bytes(payload)

    servers = [
        start("сервер_страницы", ["--root", str(page_root), "--port", str(PAGE_PORT), "--timeout", "500", "--retries", "2"]),
        start("сервер_генерации", ["--port", str(GEN_PORT), "--timeout", "500", "--retries", "2"]),
        start(
            "сервер_докачки",
            ["--root", str(resume_root), "--port", str(RESUME_PORT), "--timeout", "400", "--retries", "1", "--quiet"],
        ),
    ]
    try:
        page = tftp_get(PAGE_PORT, "data.bin:page:2:100")
        expect(page[:512].split(b"\x00", 1)[0] == b"2", "первый блок — номер страницы 2")
        expect(page[512:] == payload[100:200], "второй блок и далее — байты страницы")

        tail = tftp_get(PAGE_PORT, "data.bin:page:3:100")
        expect(tail[512:] == payload[200:], "хвост последней страницы короче размера")

        try:
            tftp_get(PAGE_PORT, "data.bin:page:9:100")
            raise SystemExit("ПРОВЕРКА НЕ ПРОШЛА: несуществующая страница должна быть ошибкой")
        except TftpError as error:
            expect("Страница не существует" in str(error), "ошибка на страницу за концом файла")

        pattern = tftp_get(GEN_PORT, "pattern:600:7")
        expect(pattern == bytes([7]) * 600, "pattern из двух блоков")

        sequence = tftp_get(GEN_PORT, "sequence:10:250")
        expect(sequence == bytes((250 + i) % 256 for i in range(10)), "sequence с переполнением байта")

        first = tftp_get(GEN_PORT, "random:6:-2:5:42")
        second = tftp_get(GEN_PORT, "random:6:-2:5:42")
        other = tftp_get(GEN_PORT, "random:6:-2:5:7")
        expect(first == second and first != other, "random повторяем при том же seed")
        expected = b"".join(
            lcg_number(42, i, -2, 5).to_bytes(4, "little", signed=True) for i in range(6)
        )
        expect(first == expected, "random совпал с формулой LCG")

        try:
            tftp_get(GEN_PORT, "random:1:5:1:1")
            raise SystemExit("ПРОВЕРКА НЕ ПРОШЛА: min > max должен быть ошибкой")
        except TftpError:
            expect(True, "random с min > max отклонён")

        source = bytes((i * 3) % 256 for i in range(3000))
        exact = bytes((i * 5) % 256 for i in range(1024))
        (local_root / "src.bin").write_bytes(source)
        (local_root / "exact.bin").write_bytes(exact)

        code = client(
            "put", "127.0.0.1", str(local_root / "src.bin"), "up.bin",
            "--port", str(RESUME_PORT), "--stop-after", "2", "--quiet",
            "--timeout", "1000", "--retries", "1",
        )
        expect(code == 2, "put останавливается после двух блоков")
        expect((resume_root / "up.bin.part").stat().st_size == 1024, "на сервере .part на 1024 байта")

        code = client(
            "put", "127.0.0.1", str(local_root / "src.bin"), "up.bin",
            "--port", str(RESUME_PORT), "--quiet", "--timeout", "2000", "--retries", "4",
        )
        expect(code == 0, "put докачался")
        expect((resume_root / "up.bin").read_bytes() == source, "загруженный файл совпал")
        expect(not (resume_root / "up.bin.part").exists(), "серверный .part убран")

        code = client(
            "put", "127.0.0.1", str(local_root / "exact.bin"), "exact.bin",
            "--port", str(RESUME_PORT), "--stop-after", "2", "--quiet",
            "--timeout", "1000", "--retries", "1",
        )
        expect(code == 2, "put файла кратного 512 обрывается на полном блоке")
        time.sleep(1.2)
        code = client(
            "put", "127.0.0.1", str(local_root / "exact.bin"), "exact.bin",
            "--port", str(RESUME_PORT), "--quiet", "--timeout", "2000", "--retries", "4",
        )
        expect(code == 0 and (resume_root / "exact.bin").read_bytes() == exact, "пустой последний блок дописан")

        code = client(
            "get", "127.0.0.1", "up.bin", str(local_root / "down.bin"),
            "--port", str(RESUME_PORT), "--stop-after", "3", "--quiet",
            "--timeout", "1000", "--retries", "1",
        )
        expect(code == 2, "get останавливается")
        expect((local_root / "down.bin.part").stat().st_size == 1536, "клиентский .part на 3 блока")

        code = client(
            "get", "127.0.0.1", "up.bin", str(local_root / "down.bin"),
            "--port", str(RESUME_PORT), "--quiet", "--timeout", "2000", "--retries", "4",
        )
        expect(code == 0 and (local_root / "down.bin").read_bytes() == source, "get докачался до исходного файла")

        # Меняем файл на сервере: старый .part по tsize должен быть выброшен.
        code = client(
            "get", "127.0.0.1", "exact.bin", str(local_root / "changed.bin"),
            "--port", str(RESUME_PORT), "--stop-after", "1", "--quiet",
            "--timeout", "1000", "--retries", "1",
        )
        expect(code == 2, "первая часть файла перед сменой размера")
        time.sleep(1.2)
        (resume_root / "exact.bin").write_bytes(b"abc")
        code = client(
            "get", "127.0.0.1", "exact.bin", str(local_root / "changed.bin"),
            "--port", str(RESUME_PORT), "--quiet", "--timeout", "2000", "--retries", "4",
        )
        expect(code == 0 and (local_root / "changed.bin").read_bytes() == b"abc", "при новом tsize качаем заново")

        plain = local_root / "plain-seq.bin"
        code = client(
            "прочитать", "127.0.0.1", "sequence:5:1", str(plain),
            "--port", str(GEN_PORT), "--quiet",
        )
        expect(code == 0 and plain.read_bytes() == bytes([1, 2, 3, 4, 5]), "команда прочитать без опций докачки")
        print("Все проверки прошли.")
    finally:
        for proc in servers:
            proc.terminate()
        for proc in servers:
            try:
                proc.wait(timeout=3)
            except subprocess.TimeoutExpired:
                proc.kill()


if __name__ == "__main__":
    os.chdir(ROOT)
    main()
