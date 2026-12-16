"""Discrete-event solutions for block 4. Seeds start at 42."""
import heapq
import json
import math
import random
import statistics
from pathlib import Path

OUT = Path(__file__).resolve().parent / "results"
OUT.mkdir(exist_ok=True)
T95 = 2.045  # approx Student t, df=29, 95%


def mean_ci(xs):
    n = len(xs)
    m = statistics.fmean(xs)
    if n < 2:
        return m, 0.0
    s = statistics.stdev(xs)
    return m, T95 * s / math.sqrt(n)


def exp(rng, mean):
    return rng.expovariate(1.0 / mean)


def poisson(rng, lam):
    # Knuth, fine for small lambda
    L = math.exp(-lam)
    k = 0
    p = 1.0
    while p > L:
        k += 1
        p *= rng.random()
    return k - 1


def task1_formula():
    rho = (1 / 5) / (1 / 4)  # 0.8
    K = 6  # 5 in queue + 1 in service
    p0 = (1 - rho) / (1 - rho ** (K + 1))
    pn = [p0 * rho ** n for n in range(K + 1)]
    lq = sum((n - 1) * pn[n] for n in range(1, K + 1))
    return {
        "rho": rho,
        "P0": p0,
        "Pbalk": pn[K],
        "Lq": lq,
        "util": 1 - p0,
    }


def sim_mm1k(seed, horizon=480.0, ia=5.0, srv=4.0, qmax=5):
    rng = random.Random(seed)
    t = 0.0
    q = 0
    busy = False
    last = 0.0
    area_q = 0.0
    busy_time = 0.0
    arrived = lost = 0
    ev = [(exp(rng, ia), "arr")]
    heapq.heapify(ev)
    while ev:
        t, kind = heapq.heappop(ev)
        if t >= horizon:
            area_q += q * (horizon - last)
            if busy:
                busy_time += horizon - last
            break
        area_q += q * (t - last)
        if busy:
            busy_time += t - last
        last = t
        if kind == "arr":
            arrived += 1
            heapq.heappush(ev, (t + exp(rng, ia), "arr"))
            if not busy:
                busy = True
                heapq.heappush(ev, (t + exp(rng, srv), "dep"))
            elif q < qmax:
                q += 1
            else:
                lost += 1
        else:  # dep
            if q > 0:
                q -= 1
                heapq.heappush(ev, (t + exp(rng, srv), "dep"))
            else:
                busy = False
    return {
        "lost": lost / arrived if arrived else 0.0,
        "lq": area_q / horizon,
        "util": busy_time / horizon,
        "arrived": arrived,
    }


def sim_two_servers(seed, horizon=4800.0, warmup=600.0):
    """Common queue. If both idle, the job goes to operator 2 (shorter mean)."""
    rng = random.Random(seed)
    t = last = 0.0
    q = []
    # servers: end time or None if idle; busy accumulated after warmup
    idle = [True, True]
    busy_t = [0.0, 0.0]
    waits = []
    ev = [(exp(rng, 3.0), "arr", None)]

    def start(now, who, job_arr):
        idle[who] = False
        if who == 0:
            dur = exp(rng, 5.0)
        else:
            dur = rng.uniform(2.0, 6.0)
        heapq.heappush(ev, (now + dur, "dep", who))
        if job_arr >= warmup and now >= warmup:
            waits.append(now - job_arr)

    while ev:
        t, kind, who = heapq.heappop(ev)
        if t >= horizon:
            span = horizon - max(last, warmup)
            if span > 0:
                for i in range(2):
                    if not idle[i] and last >= warmup:
                        busy_t[i] += horizon - last
                    elif not idle[i] and last < warmup:
                        busy_t[i] += horizon - warmup
            break
        if last >= warmup:
            for i in range(2):
                if not idle[i]:
                    busy_t[i] += t - last
        elif t > warmup:
            for i in range(2):
                if not idle[i]:
                    busy_t[i] += t - warmup
        last = t
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 3.0), "arr", None))
            if idle[0] or idle[1]:
                # prefer server 2 when both free
                choice = 1 if idle[1] else 0
                start(t, choice, t)
            else:
                q.append(t)
        else:
            idle[who] = True
            if q:
                arr = q.pop(0)
                start(t, who, arr)
    window = horizon - warmup
    return {
        "wait": statistics.fmean(waits) if waits else 0.0,
        "u1": busy_t[0] / window,
        "u2": busy_t[1] / window,
        "nwait": len(waits),
    }


def sim_machine(seed, n_parts=1000):
    """Setup every 50–70 min, non-preemptive: the current part finishes first."""
    rng = random.Random(seed)
    q = []
    state = "idle"  # idle, busy, setup
    setup_due = False
    busy_time = setup_time = idle_time = 0.0
    last = 0.0
    done = 0
    sojourn = []
    ev = [(exp(rng, 8.0), "arr"), (rng.uniform(50.0, 70.0), "due")]

    def proc():
        x = rng.gauss(10.0, 2.0)
        return x if x > 0.4 else 0.4

    def begin_setup(now):
        nonlocal state, setup_due
        setup_due = False
        state = "setup"
        heapq.heappush(ev, (now + 5.0, "setup_end"))

    def begin_part(now):
        nonlocal state
        state = "busy"
        heapq.heappush(ev, (now + proc(), "dep"))

    while done < n_parts:
        t, kind = heapq.heappop(ev)
        dt = t - last
        if state == "busy":
            busy_time += dt
        elif state == "setup":
            setup_time += dt
        else:
            idle_time += dt
        last = t
        if kind == "arr":
            q.append(t)
            heapq.heappush(ev, (t + exp(rng, 8.0), "arr"))
            if state == "idle":
                if setup_due:
                    begin_setup(t)
                else:
                    begin_part(t)
        elif kind == "due":
            if state == "busy":
                setup_due = True
            elif state == "idle":
                begin_setup(t)
        elif kind == "dep":
            arr = q.pop(0)
            sojourn.append(t - arr)
            done += 1
            if done >= n_parts:
                break
            if setup_due:
                begin_setup(t)
            elif q:
                begin_part(t)
            else:
                state = "idle"
        elif kind == "setup_end":
            heapq.heappush(ev, (t + rng.uniform(50.0, 70.0), "due"))
            if q:
                begin_part(t)
            else:
                state = "idle"
    total = last
    return {
        "sojourn": statistics.fmean(sojourn),
        "early": statistics.fmean(sojourn[:100]),
        "late": statistics.fmean(sojourn[-100:]),
        "idle_share": idle_time / total,
        "setup_share": setup_time / total,
        "busy_share": busy_time / total,
        "horizon": total,
    }


def sim_inventory(seed, days=365):
    rng = random.Random(seed)
    on_hand = 40
    # pipeline: list of (arrival_day, qty), arrival at the beginning of that day
    pipe = []
    hold = pen = orders_cost = 0.0
    order_days = 0
    stockouts = 0
    for day in range(1, days + 1):
        arrived = 0
        still = []
        for ad, qty in pipe:
            if ad <= day:
                arrived += qty
            else:
                still.append((ad, qty))
        pipe = still
        on_hand += arrived
        demand = poisson(rng, 5.0)
        on_hand -= demand
        # review every 7 days
        if day % 7 == 0:
            in_transit = sum(q for _, q in pipe)
            ip = on_hand + in_transit
            if ip < 20:
                qty = 50 - ip
                lead = rng.randint(2, 4)
                pipe.append((day + lead, qty))
                orders_cost += 10.0
                order_days += 1
        if on_hand > 0:
            hold += on_hand
        elif on_hand < 0:
            pen += -on_hand
            stockouts += 1
    total = hold * 1.0 + pen * 5.0 + orders_cost
    return {
        "daily": total / days,
        "hold": hold / days,
        "penalty": pen * 5.0 / days,
        "order": orders_cost / days,
        "stockout_days": stockouts,
        "orders": order_days,
    }


def sim_batch(seed, horizon=240.0):
    rng = random.Random(seed)
    t = 0.0
    q = []  # arrival times waiting
    waits = []
    partial = 0
    full = 0
    ev = [(exp(rng, 2.0), "arr")]
    # robot free; timer id so stale timers are ignored
    timer_id = 0
    busy = False

    def try_start(now):
        nonlocal timer_id, busy, partial, full
        if busy or not q:
            return
        if len(q) >= 6:
            take = [q.pop(0) for _ in range(6)]
            for a in take:
                waits.append(now - a)
            full += 1
            busy = True
            heapq.heappush(ev, (now + 10.0, "done"))
        else:
            timer_id += 1
            heapq.heappush(ev, (now + 15.0, "timer", timer_id))

    while ev:
        item = heapq.heappop(ev)
        t, kind = item[0], item[1]
        if t >= horizon:
            break
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 2.0), "arr"))
            q.append(t)
            if not busy and len(q) == 6:
                # cancel wait for timeout by bumping id after start
                take = [q.pop(0) for _ in range(6)]
                for a in take:
                    waits.append(t - a)
                full += 1
                busy = True
                timer_id += 1  # invalidate pending timer
                heapq.heappush(ev, (t + 10.0, "done"))
            elif not busy and len(q) == 1:
                timer_id += 1
                heapq.heappush(ev, (t + 15.0, "timer", timer_id))
        elif kind == "timer":
            tid = item[2]
            if tid != timer_id or busy or not q:
                continue
            if len(q) >= 6:
                continue
            take = q[:]
            q.clear()
            for a in take:
                waits.append(t - a)
            partial += 1
            busy = True
            heapq.heappush(ev, (t + 10.0, "done"))
        elif kind == "done":
            busy = False
            if q:
                if len(q) >= 6:
                    take = [q.pop(0) for _ in range(6)]
                    for a in take:
                        waits.append(t - a)
                    full += 1
                    busy = True
                    heapq.heappush(ev, (t + 10.0, "done"))
                else:
                    timer_id += 1
                    heapq.heappush(ev, (t + 15.0, "timer", timer_id))
    return {
        "wait": statistics.fmean(waits) if waits else 0.0,
        "partial": partial,
        "full": full,
        "n": len(waits),
    }


def sim_call(seed, horizon=4800.0, warmup=600.0, ia=2.0):
    rng = random.Random(seed)
    # queue of (priority, seq, arrival) priority 0 = VIP
    q = []
    seq = 0
    busy = 0
    n_srv = 3
    qmax = 10
    arrived = {"vip": 0, "reg": 0}
    lost = {"vip": 0, "reg": 0}
    ev = [(warmup and exp(rng, ia), "arr")]
    t = 0.0
    while ev:
        t, kind = heapq.heappop(ev)
        if t >= horizon:
            break
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, ia), "arr"))
            if t < warmup:
                # still generate the process but don't score arrivals before warmup
                vip = rng.random() < 0.30
                if busy < n_srv:
                    busy += 1
                    mean = 3.0 if vip else 6.0
                    heapq.heappush(ev, (t + exp(rng, mean), "dep"))
                elif len(q) < qmax:
                    seq += 1
                    heapq.heappush(q, (0 if vip else 1, seq, t))
                continue
            vip = rng.random() < 0.30
            key = "vip" if vip else "reg"
            arrived[key] += 1
            if busy < n_srv:
                busy += 1
                mean = 3.0 if vip else 6.0
                heapq.heappush(ev, (t + exp(rng, mean), "dep"))
            elif len(q) < qmax:
                seq += 1
                heapq.heappush(q, (0 if vip else 1, seq, t))
            else:
                lost[key] += 1
        else:
            if q:
                _, _, _arr = heapq.heappop(q)
                # service type is not stored; resample? MUST store type.
                # fixed below by storing mean in the tuple — see rewrite
                pass
    return {}  # placeholder, real function is sim_call2


def sim_call2(seed, horizon=4800.0, warmup=600.0, ia=2.0):
    rng = random.Random(seed)
    q = []  # (prio, seq, mean_service)
    seq = 0
    busy = 0
    arrived = {"vip": 0, "reg": 0}
    lost = {"vip": 0, "reg": 0}
    ev = [(exp(rng, ia), "arr")]
    while ev:
        t, kind = heapq.heappop(ev)
        if t >= horizon:
            break
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, ia), "arr"))
            vip = rng.random() < 0.30
            mean = 3.0 if vip else 6.0
            key = "vip" if vip else "reg"
            if t >= warmup:
                arrived[key] += 1
            if busy < 3:
                busy += 1
                heapq.heappush(ev, (t + exp(rng, mean), "dep"))
                if t < warmup:
                    # arrival during warmup was counted only if t>=warmup; undo if we counted wrong
                    pass
                if t < warmup and False:
                    pass
            elif len(q) < 10:
                seq += 1
                heapq.heappush(q, (0 if vip else 1, seq, mean))
            else:
                if t >= warmup:
                    lost[key] += 1
                elif t < warmup:
                    # do not score
                    pass
            # bug: arrivals before warmup that are lost were not counted, good.
            # arrivals before warmup that enter service ARE counted in arrived if I add before the check.
            # I added to arrived only when t>=warmup. Good.
            # BUT if t<warmup and lost, I don't increment lost. Good.
            # If t<warmup and queued, the later departure may free a server after warmup
            # and the queued warmup customer is served — OK for state, not scored.
        else:
            if q:
                _p, _s, mean = heapq.heappop(q)
                heapq.heappush(ev, (t + exp(rng, mean), "dep"))
            else:
                busy -= 1
    def rate(k):
        return lost[k] / arrived[k] if arrived[k] else 0.0
    return {
        "p_vip": rate("vip"),
        "p_reg": rate("reg"),
        "p_all": (lost["vip"] + lost["reg"]) / (arrived["vip"] + arrived["reg"]),
        "arrived": arrived,
        "lost": lost,
    }


def sim_hospital(seed, horizon=24.0):
    """Time unit: hours. λ=8/h, reg mean 2 min, exam 10 min, treat 60 min."""
    rng = random.Random(seed)
    # resources
    reg_busy = False
    reg_q = []
    doc_busy = 0
    doc_q = []
    bed_busy = False
    bed_q = []
    sojourn = []
    doc_busy_time = 0.0
    last = 0.0
    t = 0.0
    ev = [(exp(rng, 1 / 8.0), "arr")]

    def log_docs(now):
        nonlocal doc_busy_time, last
        doc_busy_time += doc_busy * (now - last)
        last = now

    while ev:
        t, kind, *rest = heapq.heappop(ev)
        if t >= horizon:
            log_docs(horizon)
            break
        log_docs(t)
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 1 / 8.0), "arr"))
            if not reg_busy:
                reg_busy = True
                heapq.heappush(ev, (t + exp(rng, 2 / 60.0), "reg_done", t))
            else:
                reg_q.append(t)
        elif kind == "reg_done":
            arr = rest[0]
            if reg_q:
                nxt = reg_q.pop(0)
                heapq.heappush(ev, (t + exp(rng, 2 / 60.0), "reg_done", nxt))
            else:
                reg_busy = False
            if doc_busy < 2:
                doc_busy += 1
                heapq.heappush(ev, (t + exp(rng, 10 / 60.0), "exam_done", arr))
            else:
                doc_q.append(arr)
        elif kind == "exam_done":
            arr = rest[0]
            if doc_q:
                nxt = doc_q.pop(0)
                heapq.heappush(ev, (t + exp(rng, 10 / 60.0), "exam_done", nxt))
            else:
                doc_busy -= 1
            if rng.random() < 0.3:
                if not bed_busy:
                    bed_busy = True
                    heapq.heappush(ev, (t + exp(rng, 1.0), "bed_done", arr))
                else:
                    bed_q.append(arr)
            else:
                if t <= horizon:
                    sojourn.append(t - arr)
        elif kind == "bed_done":
            arr = rest[0]
            if t <= horizon:
                sojourn.append(t - arr)
            if bed_q:
                nxt = bed_q.pop(0)
                heapq.heappush(ev, (t + exp(rng, 1.0), "bed_done", nxt))
            else:
                bed_busy = False
    return {
        "time_h": statistics.fmean(sojourn) if sojourn else None,
        "n": len(sojourn),
        "doc_util": doc_busy_time / (2 * horizon),
        "left_in_bed_q": len(bed_q) + (1 if bed_busy else 0),
    }


def sim_warehouse(seed, horizon=480.0, warmup=60.0):
    rng = random.Random(seed)
    # pickers: 3, packer: 1. An order is picked entirely by one picker.
    pick_q = []  # (arr, nlines) waiting for a picker
    pack_q = []  # (arr, pick_done_time)
    pickers = 0
    packer = False
    pick_dur = []  # sojourn of picking stage: start wait to pick done, only after warmup
    pack_dur = []
    ev = [(exp(rng, 4.0), "arr")]
    while ev:
        item = heapq.heappop(ev)
        t, kind = item[0], item[1]
        if t >= horizon:
            break
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 4.0), "arr"))
            nlines = rng.randint(1, 3)
            if pickers < 3:
                pickers += 1
                dur = sum(rng.uniform(1.0, 3.0) for _ in range(nlines))
                heapq.heappush(ev, (t + dur, "picked", t, t))
            else:
                pick_q.append((t, nlines))
        elif kind == "picked":
            arr, start_pick = item[2], item[3]
            if arr >= warmup:
                pick_dur.append(t - start_pick)
            if packer:
                pack_q.append((arr, t))
            else:
                packer = True
                heapq.heappush(ev, (t + exp(rng, 2.0), "packed", arr, t))
            if pick_q:
                a2, n2 = pick_q.pop(0)
                dur = sum(rng.uniform(1.0, 3.0) for _ in range(n2))
                heapq.heappush(ev, (t + dur, "picked", a2, t))
            else:
                pickers -= 1
        elif kind == "packed":
            arr, pack_start = item[2], item[3]
            if arr >= warmup:
                pack_dur.append(t - pack_start)
            if pack_q:
                a2, ready = pack_q.pop(0)
                heapq.heappush(ev, (t + exp(rng, 2.0), "packed", a2, t))
            else:
                packer = False
    return {
        "pick": statistics.fmean(pick_dur) if pick_dur else 0.0,
        "pack": statistics.fmean(pack_dur) if pack_dur else 0.0,
        "n": len(pack_dur),
    }


def sim_light(seed, horizon=3600.0):
    rng = random.Random(seed)
    # cycle starts green. queue = cars waiting (not the one crossing)
    q = 0
    crossing = False
    green = True
    # next light change
    phase_left_start = 0.0
    red_area = 0.0
    red_time = 0.0
    waits = []
    q_arrivals = []  # arrival times in queue
    ev = [(exp(rng, 1 / 0.2), "arr"), (30.0, "light")]
    t = last = 0.0
    green_unused = 0.0
    green_time = 0.0

    def account(now):
        nonlocal red_area, red_time, green_unused, green_time, last
        dt = now - last
        if dt < 0:
            return
        if not green:
            red_area += q * dt
            red_time += dt
        else:
            green_time += dt
            if q == 0 and not crossing:
                green_unused += dt
        last = now

    while ev:
        t, kind = heapq.heappop(ev)
        if t >= horizon:
            account(horizon)
            break
        account(t)
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 1 / 0.2), "arr"))
            if green and not crossing and q == 0:
                crossing = True
                waits.append(0.0)
                heapq.heappush(ev, (t + 2.0, "gone"))
            else:
                q += 1
                q_arrivals.append(t)
        elif kind == "gone":
            crossing = False
            if green and q > 0:
                q -= 1
                arr = q_arrivals.pop(0)
                waits.append(t - arr)
                crossing = True
                heapq.heappush(ev, (t + 2.0, "gone"))
        elif kind == "light":
            green = not green
            heapq.heappush(ev, (t + (30.0 if green else 20.0), "light"))
            if green and not crossing and q > 0:
                q -= 1
                arr = q_arrivals.pop(0)
                waits.append(t - arr)
                crossing = True
                heapq.heappush(ev, (t + 2.0, "gone"))
            if not green:
                # a car that was crossing is already committed; it finishes.
                # Spec says on red cars stop. A crossing car is mid-intersection.
                # Leave it to finish (2 s already started). OK.
                pass
    return {
        "lq_red": red_area / red_time if red_time else 0.0,
        "wait": statistics.fmean(waits) if waits else 0.0,
        "green_unused_share": green_unused / green_time if green_time else 0.0,
        "n": len(waits),
        "red_time": red_time,
    }


def sim_line(seed, horizon=480.0):
    """Buffer holds parts waiting for M2. A part on M2 is no longer in the buffer.
    M1 blocks only when the buffer is already 3 at the end of its process."""
    rng = random.Random(seed)
    in_q = 0
    buf = 0
    m1 = "idle"
    m2_busy = False
    block_t = m2_idle = m1_busy = m1_idle = 0.0
    out = 0
    last = 0.0
    ev = [(exp(rng, 6.0), "arr")]

    def account(now):
        nonlocal block_t, m2_idle, m1_busy, m1_idle, last
        dt = now - last
        if m1 == "blocked":
            block_t += dt
        elif m1 == "busy":
            m1_busy += dt
        else:
            m1_idle += dt
        if not m2_busy:
            m2_idle += dt
        last = now

    def start_m1(now):
        nonlocal m1, in_q
        in_q -= 1
        m1 = "busy"
        heapq.heappush(ev, (now + rng.uniform(4.0, 6.0), "m1done"))

    def start_m2(now):
        nonlocal m2_busy, buf
        buf -= 1
        m2_busy = True
        heapq.heappush(ev, (now + rng.uniform(3.5, 4.5), "m2done"))

    def release_blocked(now):
        """Put the finished part that was stuck on M1 into a free buffer slot."""
        nonlocal m1, buf
        buf += 1
        if not m2_busy:
            start_m2(now)
        if in_q > 0:
            start_m1(now)
        else:
            m1 = "idle"

    while ev:
        t, kind = heapq.heappop(ev)
        if t >= horizon:
            account(horizon)
            break
        account(t)
        if kind == "arr":
            heapq.heappush(ev, (t + exp(rng, 6.0), "arr"))
            in_q += 1
            if m1 == "idle":
                start_m1(t)
        elif kind == "m1done":
            if buf < 3:
                buf += 1
                if not m2_busy:
                    start_m2(t)
                if in_q > 0:
                    start_m1(t)
                else:
                    m1 = "idle"
            else:
                m1 = "blocked"
        elif kind == "m2done":
            out += 1
            m2_busy = False
            if buf > 0:
                start_m2(t)
            if m1 == "blocked" and buf < 3:
                release_blocked(t)
    return {
        "throughput_per_h": out / (horizon / 60.0),
        "block": block_t / horizon,
        "m2_idle": m2_idle / horizon,
        "m1_idle": m1_idle / horizon,
        "m1_busy": m1_busy / horizon,
        "out": out,
    }


def reps(fn, n=30, base=42):
    rows = [fn(base + i) for i in range(n)]
    keys = rows[0].keys()
    out = {}
    for k in keys:
        if isinstance(rows[0][k], (int, float)):
            m, h = mean_ci([r[k] for r in rows])
            out[k] = {"mean": m, "half": h}
        else:
            out[k] = rows[0][k]
    return out


def main():
    f = task1_formula()
    print("formula", f)
    r1 = reps(sim_mm1k)
    print("t1", r1)
    # long run check
    long = sim_mm1k(42, horizon=200_000)
    print("t1 long", long)
    r2 = reps(lambda s: sim_two_servers(s))
    print("t2", r2)
    r3 = reps(sim_machine)
    print("t3", r3)
    r4 = reps(sim_inventory)
    print("t4", r4)
    r5 = reps(sim_batch)
    print("t5", r5)
    r6 = reps(lambda s: sim_call2(s))
    print("t6", r6)
    r6b = reps(lambda s: sim_call2(s, ia=1.5))
    print("t6 ia1.5", {k: r6b[k]["mean"] for k in ("p_vip", "p_reg")})
    r7 = reps(sim_hospital)
    print("t7", r7)
    r8 = reps(sim_warehouse)
    print("t8", r8)
    r9 = reps(sim_light)
    print("t9", r9)
    r10 = reps(sim_line)
    print("t10", r10)
    # sanity: line blocking logic — print one run trace stats
    blob = {
        "formula1": f,
        "t1": r1,
        "t1_long": long,
        "t2": r2,
        "t3": r3,
        "t4": r4,
        "t5": r5,
        "t6": r6,
        "t7": r7,
        "t8": r8,
        "t9": r9,
        "t10": r10,
    }
    (OUT / "results.json").write_text(json.dumps(blob, indent=2, ensure_ascii=False))
    print("wrote", OUT / "results.json")


if __name__ == "__main__":
    main()
