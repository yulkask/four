// то же самое, но буквы в cp1251, поэтому в строках коды байт, не utf-8
// PCRE_NO_UTF8_CHECK: тут один байт = одна буква, utf-8 проверять не надо
// tables опять не передаётся в pcre_compile

#include <stdio.h>
#include <locale.h>
#include <string.h>
#include <pcre/pcre.h>

int main()
{
        /* "(ку)" в кодировке Windows-1251. */
        char pattern[] = "(\xea\xf3)";
        /* "ку-куз, кук Кузя" в Windows-1251. */
        char str[] = "\xea\xf3-\xea\xf3\xe7, \xea\xf3\xea \xca\xf3\xe7\xff";

        /* Таблица локали строится, но ниже в компиляцию не передаётся. */
        const unsigned char *tables = NULL;
        setlocale (LC_CTYPE, (const char *) "ru.RU_CP1251");
        tables = pcre_maketables();

        pcre *re;
        /* Не UTF-8: байты CP1251 нельзя проверять как многобайтный текст. */
        int options = PCRE_NO_UTF8_CHECK|PCRE_CASELESS|PCRE_MULTILINE;
        const char *error;
        int erroffset;

        printf("Test string: %s\n", str);
        printf("Patern: %s\n\n", pattern);

        re = pcre_compile( (char *) pattern, options, &error, &erroffset, NULL );

        if( !re )
                printf("pcre_compile failed: %s\n", error);
        else
        {
                int vecsize=60;
                int vector[vecsize];

                const char *substr;

                int j = 0, c = 0, count;
                while( (count = pcre_exec(re,NULL,str,strlen(str),j,PCRE_NOTEMPTY,vector,vecsize)) >= 0 )
                {
                        pcre_get_substring(str,vector,count,0,&substr);
                        printf("Expression[%d]: %s\n", c++, substr);
                        printf("Start offset: %d / length: %d\n\n", vector[0], vector[1] - vector[0]);
                        /* +1 пропускает один байт после совпадения. */
                        j = vector[1] + 1;
                        pcre_free_substring(substr);
                }
                if( !c )
                        printf("No matches found!\n");

        }
        (void)tables;
        return 0;
}
