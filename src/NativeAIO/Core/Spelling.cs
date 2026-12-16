// Correction d'une faute de frappe dans la recherche (demande de l'auteur) : ni le serveur ni les
// catalogues des addons n'en tolèrent (« family buisness » : aucun titre). Le titre le plus proche
// est cherché parmi les suggestions du serveur (/Search/Hints, par défaut la liste Cinemeta des
// titres populaires, surtout en anglais), demandées pour des morceaux du texte tapé : mots entiers
// et débuts de mots, où la faute n'est en général pas. Le calcul ne dépend pas de la TV : les
// suggestions sont données par l'appelant.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;

namespace NativeAIO.Core
{
    static class Spelling
    {
        const int MinLength = 5, MaxTerms = 12, SlowMs = 1500, OffMs = 600000;

        static readonly HashSet<string> Articles = new HashSet<string> { "the", "a", "an", "le", "la", "les", "l", "un", "une" };

        // Suggestions lentes deux fois de suite : le serveur les tire sans doute des catalogues
        // (réglage « catalogs »), une recherche complète à chaque demande. Plus rien n'est demandé
        // pendant 10 minutes.
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long offUntil;

        // Titre proche du texte tapé (son début seulement s'il n'est pas tapé en entier : « Harry
        // Potter » et non un seul des films), ou null : texte trop court, titre connu tel quel, ou rien d'assez proche.
        public static async Task<string> Nearest(string typed, Func<string, Task<List<string>>> hints)
        {
            List<string> words = Words(typed);
            string text = string.Join(" ", words);
            if (text.Length < MinLength || clock.ElapsedMilliseconds < offUntil) return null;

            List<string> terms = Terms(words);
            long t0 = clock.ElapsedMilliseconds;
            if ((await hints(text)).Count > 0) return null;
            if (clock.ElapsedMilliseconds - t0 > SlowMs)
            {
                // La première demande peut être lente (liste téléchargée par le serveur) : une seconde tranche.
                t0 = clock.ElapsedMilliseconds;
                await hints(terms[0]);
                if (clock.ElapsedMilliseconds - t0 > SlowMs) { offUntil = clock.ElapsedMilliseconds + OffMs; return null; }
            }

            var asked = new List<Task<List<string>>>();
            foreach (string t in terms) asked.Add(Try(hints, t));
            var seen = new HashSet<string>();
            string best = null;
            int bestScore = int.MaxValue, bestCut = 0;
            foreach (List<string> names in await Task.WhenAll(asked))
                foreach (string name in names)
                {
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                    int score = Score(words, Words(name), out int cut);
                    if (score < bestScore) { bestScore = score; best = name; bestCut = cut; }
                }
            // Deux demi-fautes par faute : une faute permise sous 8 lettres, deux au-delà.
            return bestScore <= (text.Length < 8 ? 2 : 4) ? FirstWords(best, bestCut) : null;
        }

        // Un morceau qui échoue n'empêche pas les autres.
        static async Task<List<string>> Try(Func<string, Task<List<string>>> hints, string term)
        {
            try { return await hints(term); }
            catch (Exception) { return new List<string>(); }
        }

        // Les n premiers mots d'un titre, tels qu'écrits (0 : tout le titre).
        static string FirstWords(string name, int n)
        {
            bool inside = false;
            int count = 0;
            for (int i = 0; n > 0 && i < name.Length; i++)
            {
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(name[i]);
                bool letter = char.IsLetterOrDigit(name[i]) || cat == UnicodeCategory.NonSpacingMark;
                if (inside && !letter && ++count == n) return name.Substring(0, i);
                inside = letter;
            }
            return name;
        }

        // Morceaux demandés au serveur, qui cherche des titres dont les mots commencent ainsi.
        static List<string> Terms(List<string> words)
        {
            var terms = new List<string>();
            void Add(string t) { if (t.Length >= 2 && terms.Count < MaxTerms && !terms.Contains(t)) terms.Add(t); }
            for (int i = 0; i + 1 < words.Count; i++)
            {
                Add(words[i] + " " + Start(words[i + 1], 2));
                Add(Start(words[i], 2) + " " + words[i + 1]);
                Add(Start(words[i], 2) + " " + Start(words[i + 1], 2));
            }
            foreach (string w in words) if (w.Length >= 3) Add(Start(w, 3));
            foreach (string w in words) if (w.Length >= 4) Add(w);
            Add(Start(words[0], 2));
            return terms;
        }

        static string Start(string w, int n) => w.Length <= n ? w : w.Substring(0, n);

        // Écart en demi-fautes, avec ou sans l'article du début. Titre pas fini de taper : comparé
        // à son début, avec une demi-faute de plus pour qu'un titre entier passe devant ; cut :
        // nombre de mots de ce début, 0 pour le titre entier.
        static int Score(List<string> typed, List<string> name, out int cut)
        {
            int best = Compare(typed, name, out cut);
            List<string> a = Bare(typed), b = Bare(name);
            if (a == typed && b == name) return best;
            int other = Compare(a, b, out int otherCut);
            if (other >= best) return best;
            cut = otherCut == 0 ? 0 : otherCut + name.Count - b.Count;
            return other;
        }

        static int Compare(List<string> typedWords, List<string> nameWords, out int cut)
        {
            string typed = string.Join(" ", typedWords), name = string.Join(" ", nameWords);
            cut = 0;
            int best = Math.Abs(typed.Length - name.Length) > 2 ? int.MaxValue : 2 * Distance(typed, name);
            if (typed.Length < 8) return best;
            // Début d'une lettre de plus ou de moins : la faute peut être une lettre oubliée ou en trop.
            for (int n = typed.Length - 1; n <= typed.Length + 1 && n < name.Length; n++)
            {
                string start = name.Substring(0, n).TrimEnd();
                int d = 2 * Distance(typed, start) + 1;
                if (d >= best) continue;
                best = d;
                cut = start.Split(' ').Length;
            }
            return best;
        }

        static List<string> Bare(List<string> words) =>
            words.Count > 1 && Articles.Contains(words[0]) ? words.GetRange(1, words.Count - 1) : words;

        // Nombre de fautes entre deux textes : lettre en trop, oubliée ou remplacée, ou deux
        // lettres voisines inversées (distance de Damerau-Levenshtein restreinte).
        static int Distance(string a, string b)
        {
            int[] before = new int[b.Length + 1], last = new int[b.Length + 1], row = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) last[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int d = Math.Min(Math.Min(last[j], row[j - 1]) + 1, last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d = Math.Min(d, before[j - 2] + 1);
                    row[j] = d;
                }
                int[] free = before;
                before = last;
                last = row;
                row = free;
            }
            return last[b.Length];
        }

        // Mots sans accents, majuscules ni ponctuation (aussi pour le tri des résultats).
        public static List<string> Words(string text)
        {
            string s = text ?? "";
            try { s = s.Normalize(NormalizationForm.FormD); }
            catch (Exception) { }
            var words = new List<string>();
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.SpacingCombiningMark || cat == UnicodeCategory.EnclosingMark) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
                else if (sb.Length > 0) { words.Add(sb.ToString()); sb.Clear(); }
            }
            if (sb.Length > 0) words.Add(sb.ToString());
            return words;
        }
    }
}
