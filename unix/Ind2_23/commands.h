#pragma once
#include <string>
#include <vector>
// Одна команда после разбора. Элемент 0 — имя, остальные элементы — аргументы.
using Args = std::vector<std::string>;
int builtin(const Args &args); // -1 означает внешнюю программу
