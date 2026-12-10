// Задание 1. Неизменяемый стек на односвязном списке.
// функциональный

type 'a Stack =
    | Empty
    | Cons of 'a * 'a Stack

let empty = Empty

let isEmpty stack =
    match stack with
    | Empty -> true
    | Cons _ -> false

let push value stack = Cons (value, stack)

let peek stack =
    match stack with
    | Cons (value, _) -> Some value
    | Empty -> None

let pop stack =
    match stack with
    | Cons (value, rest) -> Some (value, rest)
    | Empty -> None

let rec show stack =
    match stack with
    | Empty -> "[]"
    | Cons (value, rest) -> string value + " :: " + show rest

let s0 = empty
let s1 = push 1 s0
let s2 = push 2 s1

match pop s2, peek s1, peek s0 with
| Some (top, afterPop), Some one, None ->
    printfn "peek s2 = %A" (peek s2)
    printfn "pop s2 = (%d, %s)" top (show afterPop)
    printfn "peek s1 = %d" one
    printfn "peek s0 = пусто"
    printfn "после pop s2 стек s2 всё ещё %s" (show s2)
    printfn "pop вернул тот же объект, что s1: %b" (LanguagePrimitives.PhysicalEquality afterPop s1)
    printfn "повторный pop пустого: %A" (pop empty)
    if top <> 2 || not (LanguagePrimitives.PhysicalEquality afterPop s1) then
        failwith "push/pop"
    match pop s1 with
    | Some (1, rest) when isEmpty rest -> printfn "тесты прошли"
    | _ -> failwith "один элемент"
| _ -> failwith "старые версии"
// peek s2 => 2, pop => (2, s1), peek s1 => 1, peek s0 => пусто
