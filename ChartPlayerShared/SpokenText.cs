using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ChartPlayer
{
    /// <summary>
    /// Turns a written name into the words someone says for it, as a speech model knows them (in English): "Blink-182"
    /// is "blink one eighty two".
    /// </summary>
    public static class SpokenText
    {
        static readonly string[] SmallNumbers =
        {
            "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
            "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"
        };

        static readonly string[] Tens =
        {
            "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"
        };

        /// <summary>The words, in lower case with single spaces. Empty if there are none.</summary>
        public static string FromName(string name)
        {
            // What's in parentheses is seldom said ("(Live)", "(Remastered)"), unless there is nothing else
            string words = GetWords(Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " "));

            return (words.Length > 0) ? words : GetWords(name);
        }

        /// <summary>As FromName, for a name that can be words run together: "DeadBy11" is "dead by eleven".</summary>
        public static string FromCompoundName(string name)
        {
            return FromName(Regex.Replace(name, @"(?<=\p{Ll})(?=\p{Lu})", " "));
        }

        /// <summary>
        /// Finds the phrase most like the text, letter by letter: words are often heard as others that sound alike, or
        /// split differently ("radio head"). Returns its index, or -1 if none is like it, or several are as much.
        /// </summary>
        /// <param name="minSimilarity">From 0 (nothing alike) to 1 (the same).</param>
        /// <param name="minLead">How much more like it than the next phrase it has to be.</param>
        public static int FindClosest(string text, IReadOnlyList<string> phrases, float minSimilarity, float minLead)
        {
            string letters = text.Replace(" ", "");
            int closest = -1;
            float best = 0;
            float next = 0;

            for (int i = 0; i < phrases.Count; i++)
            {
                float similarity = GetSimilarity(letters, phrases[i].Replace(" ", ""));

                if (similarity > best)
                {
                    next = best;
                    best = similarity;
                    closest = i;
                }
                else if (similarity > next)
                {
                    next = similarity;
                }
            }

            return ((best >= minSimilarity) && (best - next >= minLead)) ? closest : -1;
        }

        // From the number of letters to change, add or remove (the Levenshtein distance)
        static float GetSimilarity(string a, string b)
        {
            int length = Math.Max(a.Length, b.Length);

            if (length == 0)
                return 1;

            int[] previous = new int[b.Length + 1];
            int[] current = new int[b.Length + 1];

            for (int j = 0; j <= b.Length; j++)
            {
                previous[j] = j;
            }

            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;

                for (int j = 1; j <= b.Length; j++)
                {
                    int change = previous[j - 1] + ((a[i - 1] == b[j - 1]) ? 0 : 1);

                    current[j] = Math.Min(change, Math.Min(previous[j], current[j - 1]) + 1);
                }

                (previous, current) = (current, previous);
            }

            return 1 - ((float)previous[b.Length] / length);
        }

        static string GetWords(string text)
        {
            text = RemoveAccents(text).ToLowerInvariant().Replace('\u2019', '\'');

            text = Regex.Replace(text, @"#(?=\d)", " number ");
            text = Regex.Replace(text, "[&+]", " and ");
            text = text.Replace("%", " percent ");
            text = Regex.Replace(text, @"([0-9]+)(st|nd|rd|th)\b", match => " " + OrdinalWords(match.Groups[1].Value) + " ");
            text = Regex.Replace(text, "[0-9]+", match => " " + NumberWords(match.Value) + " ");
            text = Regex.Replace(text, @"[^\p{L}' ]", " ");

            return string.Join(' ', text.Split(' ').Select(CleanWord).Where(word => word.Length > 0));
        }

        static string CleanWord(string word)
        {
            string trimmed = word.Trim('\'');

            // "rockin'"
            if (word.EndsWith("in'") && (trimmed.Length > 3))
                return trimmed + "g";

            return trimmed;
        }

        static string RemoveAccents(string text)
        {
            return new string(text.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        }

        // As names say them, which is mostly in pairs: 311 is "three eleven", 1979 "nineteen seventy nine"
        static string NumberWords(string digits)
        {
            // One by one: a leading zero, or too long to be said as a number
            if ((digits.Length > 4) || ((digits.Length > 1) && (digits[0] == '0')))
                return string.Join(' ', digits.Select(digit => SmallNumbers[digit - '0']));

            int number = int.Parse(digits, CultureInfo.InvariantCulture);

            if (number < 100)
                return PairWords(number);

            int rest = number % 100;

            if ((number >= 1000) && (number % 1000 < 10))
                return SmallNumbers[number / 1000] + " thousand" + ((rest > 0) ? (" " + SmallNumbers[rest]) : "");

            if (rest == 0)
                return PairWords(number / 100) + " hundred";

            return PairWords(number / 100) + ((rest < 10) ? " oh " : " ") + PairWords(rest);
        }

        // "21st" is "twenty first"
        static string OrdinalWords(string digits)
        {
            string words = NumberWords(digits);
            int lastStart = words.LastIndexOf(' ') + 1;

            return words.Substring(0, lastStart) + GetOrdinal(words.Substring(lastStart));
        }

        static string GetOrdinal(string word)
        {
            switch (word)
            {
                case "one":
                    return "first";
                case "two":
                    return "second";
                case "three":
                    return "third";
                case "five":
                    return "fifth";
                case "eight":
                    return "eighth";
                case "nine":
                    return "ninth";
                case "twelve":
                    return "twelfth";
                default:
                    return (word.EndsWith('y') ? (word.Substring(0, word.Length - 1) + "ie") : word) + "th";
            }
        }

        static string PairWords(int number)
        {
            if (number < 20)
                return SmallNumbers[number];

            return Tens[number / 10] + ((number % 10 > 0) ? (" " + SmallNumbers[number % 10]) : "");
        }
    }
}
