// Recalage par le texte : chaque réplique de la piste du fichier (calée sur la vidéo) est
// cherchée par ses mots dans un fichier de même langue, soit la piste du serveur affichée,
// soit la piste source d'une traduction qui a les mêmes horaires (traductions de SubMaker).
// Chaque paire trouvée donne un décalage ; on retient celui sur lequel plusieurs paires
// récentes s'accordent, et on le suit au fil de la lecture (coupure, générique différent).
//
// Essai sur la TV (2026-12-13, un épisode, 47 répliques du fichier) : 42 retrouvées, textes
// proches mais pas identiques, découpages souvent différents (une ligne du fichier source
// coupée en deux répliques dans la vidéo), une seule fausse paire, lointaine.
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace NativeAIO.Core
{
    class TextSync
    {
        const double MinScore = 0.6;      // part de mots communs pour retenir une paire
        const double FarPenalty = 0.15;   // paire loin du décalage en cours : moins crue
        const int FarMs = 60000;
        // Les débuts des répliques varient de quelques dixièmes de seconde d'un fichier à l'autre :
        // sur 11 paires et sans corriger moins de 0,4 s, le décalage ne va plus et vient plus
        // (9,3 / 9,7 s alternés avec 7 paires et 0,15 s, essai du 2026-12-13).
        const int Recent = 11, Agree = 3, AgreeMs = 500, NudgeMs = 400;

        static readonly Regex Marks = new Regex(@"<[^>]*>|\{[^}]*\}|\[[^\]]*\]|\([^)]*\)");

        readonly List<Cue> reference;
        readonly string[][] words;
        readonly HashSet<string>[] sets;
        readonly List<int> recent = new List<int>(); // décalages des dernières paires
        int? applied;
        public int Heard, Matched;
        public string LastPair; // dernière paire, pour le journal de la sonde

        public TextSync(List<Cue> reference)
        {
            this.reference = reference;
            words = new string[reference.Count][];
            sets = new HashSet<string>[reference.Count];
            for (int i = 0; i < reference.Count; i++)
            {
                words[i] = Words(reference[i].Text);
                sets[i] = new HashSet<string>(words[i]);
            }
        }

        public bool Found => applied != null;

        // Réplique du fichier reçue (début « at » en ms, durée) : le décalage à appliquer quand
        // il est établi ou qu'il change, sinon null.
        public int? Add(string text, int at, int duration)
        {
            Heard++;
            LastPair = null;
            string[] w = Words(text);
            if (w.Length < 2) return null; // « Oui. », « Quoi ? » : trop courants
            var own = new HashSet<string>(w);
            double best = 0;
            int bi = -1;
            for (int i = 0; i < words.Length; i++)
            {
                if (words[i].Length == 0) continue;
                int k = 0;
                foreach (string x in own) if (sets[i].Contains(x)) k++;
                if (k == 0) continue;
                double score = 2.0 * k / (own.Count + sets[i].Count);
                if (applied != null && Math.Abs(at - reference[i].Start - applied.Value) > FarMs) score -= FarPenalty;
                if (score > best) { best = score; bi = i; }
            }
            if (bi < 0 || best < MinScore) return null;
            // Début de la réplique de référence retrouvé : on cale les débuts ; sa fin seulement
            // (seconde moitié d'une ligne coupée en deux dans la vidéo) : on cale les fins.
            string[] v = words[bi];
            int shift;
            if (w[0] == v[0]) shift = at - reference[bi].Start;
            else if (w[w.Length - 1] == v[v.Length - 1]) shift = at + duration - reference[bi].End;
            else return null;
            Matched++;
            LastPair = $"paire {Matched} ({best:0.00}) : {shift} ms";
            recent.Add(shift);
            if (recent.Count > Recent) recent.RemoveAt(0);
            // Groupe le plus fourni de décalages proches ; son médian s'il est assez fourni.
            int bestN = 0, mid = 0;
            foreach (int c in recent)
            {
                List<int> g = recent.FindAll(x => Math.Abs(x - c) <= AgreeMs);
                if (g.Count <= bestN) continue;
                g.Sort();
                bestN = g.Count;
                mid = g[g.Count / 2];
            }
            if (bestN < Agree) return null;
            if (applied != null && Math.Abs(mid - applied.Value) < NudgeMs) return null;
            applied = mid;
            return mid;
        }

        // Mots d'une réplique, en minuscules, sans balises, indications entre crochets ou
        // parenthèses (malentendants), ni ponctuation.
        public static string[] Words(string text)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];
            string t = Marks.Replace(text.Replace("\\N", " ").Replace("\\n", " "), " ").Replace('’', '\'').ToLowerInvariant();
            var list = new List<string>();
            var sb = new StringBuilder();
            foreach (char ch in t)
            {
                if (char.IsLetterOrDigit(ch) || (ch == '\'' && sb.Length > 0)) { sb.Append(ch); continue; }
                Flush(sb, list);
            }
            Flush(sb, list);
            return list.ToArray();
        }

        static void Flush(StringBuilder sb, List<string> list)
        {
            if (sb.Length == 0) return;
            list.Add(sb.ToString().TrimEnd('\''));
            sb.Clear();
        }

        // Deux fichiers aux mêmes horaires, réplique pour réplique (au moins 90 % des débuts et
        // fins communs) : une traduction et son fichier source.
        public static bool SameTimes(List<Cue> a, List<Cue> b)
        {
            if (a == null || b == null || a.Count == 0 || b.Count == 0) return false;
            var times = new HashSet<long>();
            foreach (Cue c in b) times.Add((long)(c.Start / 10) * 1000000 + c.End / 10);
            int same = 0;
            foreach (Cue c in a) if (times.Contains((long)(c.Start / 10) * 1000000 + c.End / 10)) same++;
            return same >= 0.9 * Math.Max(a.Count, b.Count);
        }
    }
}
