#include <errno.h>
#include <pcre.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

// пары смещений от pcre_exec, [0] и [1] это всё совпадение
#define OVECCOUNT 60

// строка, которую по ходу дописываем
struct buffer {
	char *data;
	size_t length;
	size_t capacity;
};

// одно правило из словаря, уже скомпилированное
struct rule {
	char *pattern;
	char *replacement;
	pcre *re;
	pcre_extra *extra; // от pcre_study, может быть NULL
};

static void die(const char *message)
{
	perror(message);
	exit(EXIT_FAILURE);
}

static void buffer_init(struct buffer *buffer)
{
	buffer->data = malloc(1);
	if (buffer->data == NULL)
		die("malloc");
	buffer->data[0] = '\0';
	buffer->length = 0;
	buffer->capacity = 1;
}

// дописать кусок, если не влезает то realloc в два раза
static void buffer_append(struct buffer *buffer, const char *bytes, size_t count)
{
	size_t need = buffer->length + count + 1;
	char *grown;

	if (need > buffer->capacity) {
		size_t capacity = buffer->capacity;

		while (capacity < need)
			capacity *= 2;
		grown = realloc(buffer->data, capacity);
		if (grown == NULL)
			die("realloc");
		buffer->data = grown;
		buffer->capacity = capacity;
	}
	memcpy(buffer->data + buffer->length, bytes, count);
	buffer->length += count;
	buffer->data[buffer->length] = '\0';
}

// один символ utf-8. кириллица это 2 байта, возвращаем сколько байт съели
static size_t utf8_next(const char *text, size_t length, unsigned int *codepoint)
{
	const unsigned char *bytes = (const unsigned char *)text;

	if (length == 0)
		return 0;
	if (bytes[0] < 0x80) {
		*codepoint = bytes[0];
		return 1;
	}
	if ((bytes[0] & 0xE0) == 0xC0 && length >= 2 && (bytes[1] & 0xC0) == 0x80) {
		*codepoint = ((unsigned int)(bytes[0] & 0x1F) << 6) | (bytes[1] & 0x3F);
		return 2;
	}
	if ((bytes[0] & 0xF0) == 0xE0 && length >= 3 &&
	    (bytes[1] & 0xC0) == 0x80 && (bytes[2] & 0xC0) == 0x80) {
		*codepoint = ((unsigned int)(bytes[0] & 0x0F) << 12) |
			     ((unsigned int)(bytes[1] & 0x3F) << 6) |
			     (bytes[2] & 0x3F);
		return 3;
	}
	if ((bytes[0] & 0xF8) == 0xF0 && length >= 4 &&
	    (bytes[1] & 0xC0) == 0x80 && (bytes[2] & 0xC0) == 0x80 &&
	    (bytes[3] & 0xC0) == 0x80) {
		*codepoint = ((unsigned int)(bytes[0] & 0x07) << 18) |
			     ((unsigned int)(bytes[1] & 0x3F) << 12) |
			     ((unsigned int)(bytes[2] & 0x3F) << 6) |
			     (bytes[3] & 0x3F);
		return 4;
	}
	*codepoint = bytes[0];
	return 1;
}

// обратно, номер символа в байты
static int utf8_put(unsigned int codepoint, char out[4])
{
	if (codepoint < 0x80) {
		out[0] = (char)codepoint;
		return 1;
	}
	if (codepoint < 0x800) {
		out[0] = (char)(0xC0 | (codepoint >> 6));
		out[1] = (char)(0x80 | (codepoint & 0x3F));
		return 2;
	}
	if (codepoint < 0x10000) {
		out[0] = (char)(0xE0 | (codepoint >> 12));
		out[1] = (char)(0x80 | ((codepoint >> 6) & 0x3F));
		out[2] = (char)(0x80 | (codepoint & 0x3F));
		return 3;
	}
	out[0] = (char)(0xF0 | (codepoint >> 18));
	out[1] = (char)(0x80 | ((codepoint >> 12) & 0x3F));
	out[2] = (char)(0x80 | ((codepoint >> 6) & 0x3F));
	out[3] = (char)(0x80 | (codepoint & 0x3F));
	return 4;
}

// буква латиницы или кириллицы, ё тоже. пробел не буква
static int is_letter(unsigned int codepoint)
{
	return (codepoint >= 'A' && codepoint <= 'Z') ||
	       (codepoint >= 'a' && codepoint <= 'z') ||
	       (codepoint >= 0x0410 && codepoint <= 0x044F) || // А..я
	       codepoint == 0x0401 || codepoint == 0x0451;     // Ё и ё
}

static int is_upper(unsigned int codepoint)
{
	return (codepoint >= 'A' && codepoint <= 'Z') ||
	       (codepoint >= 0x0410 && codepoint <= 0x042F) || // А..Я
	       codepoint == 0x0401;
}

// а-я идут сразу после А-Я, разница 0x20, ё отдельно
static unsigned int to_upper(unsigned int codepoint)
{
	if (codepoint >= 'a' && codepoint <= 'z')
		return codepoint - ('a' - 'A');
	if (codepoint >= 0x0430 && codepoint <= 0x044F)
		return codepoint - 0x20;
	if (codepoint == 0x0451)
		return 0x0401;
	return codepoint;
}

// ЛУТШЕ -> ЛУЧШЕ, Лутше -> Лучше, лутше остаётся строчными
static char *match_case(const char *found, size_t found_length, const char *replacement)
{
	unsigned int codepoint;
	size_t index = 0;
	size_t step;
	int letters = 0;
	int uppers = 0;
	int first_is_upper = 0;
	int seen_letter = 0;
	struct buffer out;
	int capitalize_next = 0;
	char encoded[4];

	while (index < found_length) {
		step = utf8_next(found + index, found_length - index, &codepoint);
		if (step == 0)
			break;
		if (is_letter(codepoint)) {
			if (!seen_letter)
				first_is_upper = is_upper(codepoint);
			seen_letter = 1;
			letters++;
			if (is_upper(codepoint))
				uppers++;
		}
		index += step;
	}

	buffer_init(&out);
	if (letters > 0 && uppers == letters) { // всё слово большими буквами
		index = 0;
		while (replacement[index] != '\0') {
			size_t consumed = utf8_next(replacement + index,
						    strlen(replacement + index), &codepoint);

			if (consumed == 0)
				break;
			buffer_append(&out, encoded,
				      (size_t)utf8_put(to_upper(codepoint), encoded));
			index += consumed;
		}
		return out.data;
	}

	// большая только первая буква, поднимаем первую в замене
	capitalize_next = letters > 0 && first_is_upper && uppers == 1;
	index = 0;
	while (replacement[index] != '\0') {
		step = utf8_next(replacement + index, strlen(replacement + index), &codepoint);
		if (step == 0)
			break;
		if (capitalize_next && is_letter(codepoint)) {
			codepoint = to_upper(codepoint);
			capitalize_next = 0;
		}
		buffer_append(&out, encoded, (size_t)utf8_put(codepoint, encoded));
		index += step;
	}
	return out.data;
}

// файл целиком в строку, rb чтобы перевод строки не трогался
static char *read_file(const char *path)
{
	FILE *file = fopen(path, "rb");
	long size;
	char *text;

	if (file == NULL)
		die(path);
	if (fseek(file, 0, SEEK_END) != 0)
		die(path);
	size = ftell(file);
	if (size < 0)
		die(path);
	if (fseek(file, 0, SEEK_SET) != 0)
		die(path);
	text = malloc((size_t)size + 1);
	if (text == NULL)
		die("malloc");
	if (fread(text, 1, (size_t)size, file) != (size_t)size) {
		free(text);
		die(path);
	}
	text[size] = '\0';
	fclose(file);
	return text;
}

static struct rule *add_rule(struct rule *rules, size_t *count, const char *pattern,
			     const char *replacement, int line_number)
{
	char *wrapped;
	const char *error = NULL;
	int error_offset = 0;
	pcre *re;
	pcre_extra *extra;
	struct rule *grown;

	wrapped = malloc(strlen(pattern) + sizeof("\\b(?:)\\b"));
	if (wrapped == NULL)
		die("malloc");
	// \b чтобы не задеть кусок слова, например лудшесть
	sprintf(wrapped, "\\b(?:%s)\\b", pattern);

	// UTF8 для русских букв, UCP чтобы \b их видел, CASELESS без регистра
	re = pcre_compile(wrapped, PCRE_UTF8 | PCRE_UCP | PCRE_CASELESS,
			  &error, &error_offset, NULL);
	if (re == NULL) {
		fprintf(stderr, "Словарь, строка %d: шаблон «%s» не собрался: %s\n",
			line_number, pattern, error);
		free(wrapped);
		exit(EXIT_FAILURE);
	}
	extra = pcre_study(re, 0, &error);
	// пустой error и NULL от study это нормально, просто нечего ускорять
	if (error != NULL) {
		fprintf(stderr, "Словарь, строка %d: pcre_study: %s\n", line_number, error);
		pcre_free(re);
		free(wrapped);
		exit(EXIT_FAILURE);
	}

	grown = realloc(rules, (*count + 1) * sizeof(*rules));
	if (grown == NULL)
		die("realloc");
	grown[*count].pattern = wrapped;
	grown[*count].replacement = strdup(replacement);
	grown[*count].re = re;
	grown[*count].extra = extra;
	if (grown[*count].replacement == NULL)
		die("strdup");
	(*count)++;
	return grown;
}

// строки с # и пустые пропускаем, режем по первому ':'
static struct rule *load_rules(const char *path, size_t *count)
{
	FILE *file = fopen(path, "r");
	char line[4096];
	int line_number = 0;
	struct rule *rules = NULL;

	*count = 0;
	if (file == NULL)
		die(path);

	while (fgets(line, sizeof line, file) != NULL) {
		char *separator;
		char *end;

		line_number++;
		end = line + strlen(line);
		while (end > line && (end[-1] == '\n' || end[-1] == '\r'))
			*--end = '\0';
		if (line[0] == '\0' || line[0] == '#')
			continue;
		separator = strchr(line, ':'); // слева шаблон, справа замена
		if (separator == NULL || separator == line) {
			fprintf(stderr, "Словарь, строка %d: нужна запись «шаблон:замена»\n",
				line_number);
			exit(EXIT_FAILURE);
		}
		*separator = '\0';
		rules = add_rule(rules, count, line, separator + 1, line_number);
	}
	if (ferror(file))
		die(path);
	fclose(file);
	if (*count == 0) {
		fprintf(stderr, "В словаре %s нет правил\n", path);
		exit(EXIT_FAILURE);
	}
	return rules;
}

// одно правило по всему тексту: кусок до совпадения копируем, вместо совпадения замена
static char *apply_rule(const struct rule *rule, const char *text)
{
	struct buffer out;
	size_t length = strlen(text);
	size_t offset = 0;
	int ovector[OVECCOUNT];

	buffer_init(&out);
	while (offset <= length) {
		int count = pcre_exec(rule->re, rule->extra, text, (int)length, // ищем с offset
				      (int)offset, 0, ovector, OVECCOUNT);
		char *cased;
		size_t match_start;
		size_t match_end;

		if (count == PCRE_ERROR_NOMATCH)
			break;
		if (count < 0) {
			fprintf(stderr, "pcre_exec: код %d\n", count);
			exit(EXIT_FAILURE);
		}
		// если групп слишком много, count будет 0, но [0] и [1] всё равно начало и конец
		match_start = (size_t)ovector[0];
		match_end = (size_t)ovector[1];
		buffer_append(&out, text + offset, match_start - offset);
		cased = match_case(text + match_start, match_end - match_start,
				   rule->replacement);
		buffer_append(&out, cased, strlen(cased));
		free(cased);
		if (match_end == match_start) {
			// пустое совпадение, иначе зациклимся
			unsigned int codepoint;
			size_t step = utf8_next(text + match_end, length - match_end, &codepoint);

			buffer_append(&out, text + match_end, step == 0 ? 1 : step);
			offset = match_end + (step == 0 ? 1 : step);
		} else {
			offset = match_end; // дальше ищем после этого слова
		}
	}
	buffer_append(&out, text + offset, length - offset);
	return out.data;
}

static void free_rules(struct rule *rules, size_t count)
{
	size_t i;

	for (i = 0; i < count; i++) {
		pcre_free(rules[i].re);
		if (rules[i].extra != NULL)
			pcre_free_study(rules[i].extra);
		free(rules[i].pattern);
		free(rules[i].replacement);
	}
	free(rules);
}

int main(int argc, char *argv[])
{
	size_t count = 0;
	size_t i;
	struct rule *rules;
	char *text;

	if (argc != 3) {
		fprintf(stderr, "Использование: %s <словарь> <текст>\n", argv[0]);
		return EXIT_FAILURE;
	}

	rules = load_rules(argv[1], &count);
	text = read_file(argv[2]);
	for (i = 0; i < count; i++) {
		char *next = apply_rule(&rules[i], text); // следующее правило уже по исправленному тексту

		free(text);
		text = next;
	}
	fputs(text, stdout);
	free(text);
	free_rules(rules, count);
	return EXIT_SUCCESS;
}
