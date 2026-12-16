// ищем все «куз» в строке, CASELESS вместе с UTF8 ловит и «Куз»
// tables собирается, но в pcre_compile передаётся NULL, так что локаль не используется
// j = vector[1] + 1 сдвигает поиск на байт дальше конца, можно попасть в середину буквы

#include <pcre.h>
#include <stdio.h>
#include <locale.h>
#include <string.h>

int main()
{
	char pattern[] = "(куз)";	// шаблон (регулярное выражение)
					// если ищем несколько совпадений, то берем в круглые скобки
	char str[] = "ку-куз, кук Кузя";	// разбираемая строка
        
	// создание таблицы перекодировки для локали ru
	const unsigned char *tables = NULL;
	setlocale (LC_CTYPE, (const char *) "ru.");
	tables = pcre_maketables();

	// компилирование регулярного выражения во внутреннее представление
	pcre *re;		/* переменная для хранения скомпилированного регулярного выражения */
	pcre_extra *re_ext;	/* переменная для хранения дополнительных данных */
	int options = PCRE_UTF8|PCRE_CASELESS|PCRE_MULTILINE;		/* опции компиляции */
	const char *error;
	int erroffset;
	
	printf("Test string: %s\n", str);
	printf("Patern: %s\n\n", pattern);
	
	re = pcre_compile( (char *) pattern, options, &error, &erroffset, NULL );	/* компиляция */

	if( !re ) // в случае ошибки компиляции выражения
		printf("pcre_compile failed: %s\n", error);
	else
	{
		int vecsize=60;		/* размер массива для результатов */
		int vector[vecsize];	/* массив для результатов */

		const char *substr;
		
		re_ext=pcre_study(re,0,&error); // speed up matching
		if( !re_ext )		// в случае ошибки
			printf("pcre_study failed: %s\n", error);
		
		int j=0, c=0, count;
		while( (count = pcre_exec(re,re_ext,str,strlen(str),j,PCRE_NOTEMPTY,vector,vecsize)) >= 0 )
		{
			pcre_get_substring(str,vector,count,0,&substr);
			printf("Expression[%d]: %s\n", c++, substr);
			printf("Start offset: %d / length: %d\n\n", vector[0], vector[1] - vector[0]);
			j = vector[1] + 1;
			pcre_free_substring(substr);
		}
		if( !c )		// Если не найдено ни одного
			printf("No matches found!\n");
		
	}
	return 0;
}
