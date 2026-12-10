// Задание 2. Неизменяемая очередь на двух списках.
// функциональный
// Встроенный list уже неизменяемый односвязный список: x :: xs не трогает xs.

type 'a Queue = { Front: 'a list; Back: 'a list }

let empty = { Front = []; Back = [] }

let isEmpty queue =
    match queue.Front, queue.Back with
    | [], [] -> true
    | _ -> false

let enqueue value queue =
    { queue with Back = value :: queue.Back }

let normalize queue =
    match queue.Front with
    | [] -> { Front = List.rev queue.Back; Back = [] }
    | _ -> queue

let dequeue queue =
    // После normalize пустой Front значит, что очередь пуста целиком:
    // непустой back уже перевёрнут в front.
    let ready = normalize queue
    match ready.Front with
    | [] -> None
    | value :: rest -> Some (value, { Front = rest; Back = ready.Back })

let peek queue =
    match (normalize queue).Front with
    | value :: _ -> Some value
    | [] -> None

let rec show queue =
    match dequeue queue with
    | None -> "[]"
    | Some (value, rest) -> string value + " <- " + show rest

let q0 = empty
let q1 = enqueue 1 q0
let q2 = enqueue 2 q1
let q3 = enqueue 3 q2

match dequeue q3 with
| None -> failwith "q3 пуста"
| Some (first, q4) ->
    match dequeue q4 with
    | None -> failwith "q4 пуста"
    | Some (second, q5) ->
        printfn "peek q3 = %A" (peek q3)
        printfn "dequeue q3 = (%d, %s)" first (show q4)
        printfn "peek q4 = %A" (peek q4)
        printfn "dequeue q4 = (%d, %s)" second (show q5)
        printfn "peek q5 = %A" (peek q5)
        printfn "старая q3 после извлечений всё ещё %s" (show q3)
        printfn "повторный dequeue пустой: %A" (dequeue empty)
        if first <> 1 || peek q4 <> Some 2 || second <> 2 || peek q5 <> Some 3 then
            failwith "fifo"
        if show q3 <> "1 <- 2 <- 3 <- []" then
            failwith "старая версия"
        let alone = enqueue 7 empty
        match dequeue alone with
        | Some (7, rest) when isEmpty rest -> printfn "тесты прошли"
        | _ -> failwith "один элемент"
// peek q3 => 1, затем 2, затем 3
