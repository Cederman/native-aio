// Intro et résumé laissés la première fois, passés ensuite (demande de l'auteur, 2026-12-16) :
// réglage « Laisser la première fois » des passages Intros et Résumés. « Première fois » = une
// fois par saison d'une série : un nouveau générique de saison est entendu, et le résumé du premier
// épisode (la saison d'avant) est vu. Un film compte pour lui-même.
// Noté quand le passage a été regardé jusqu'au bout ou passé à la main ; pas si on quitte au milieu.
// Gardé sur la TV par utilisateur, les 500 plus récents, dans la préférence play.heard.{utilisateur}
// (une ligne « série|saison|type » par passage). Lu une fois, écrit par Store.
using System;
using System.Collections.Generic;
using Tizen.Applications;

namespace NativeAIO.Core
{
    static class FirstTime
    {
        const int Max = 500;

        static List<string> list;
        static string listUser;

        static string Key => "play.heard." + Session.UserId;

        static List<string> Load()
        {
            if (list != null && listUser == Session.UserId) return list;
            listUser = Session.UserId;
            list = new List<string>();
            try
            {
                if (Preference.Contains(Key))
                    list.AddRange((Preference.Get<string>(Key) ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            }
            catch (Exception) { }
            return list;
        }

        static string Line(Item it, string type) => (it.SeriesId ?? it.Id) + "|" + (it.ParentIndexNumber ?? -1) + "|" + type;

        // Ce passage a déjà été entendu ou vu dans cette saison.
        public static bool Done(Item it, string type) => Load().Contains(Line(it, type));

        public static void Note(Item it, string type)
        {
            List<string> l = Load();
            string line = Line(it, type);
            if (l.Contains(line)) return;
            l.Insert(0, line);
            if (l.Count > Max) l.RemoveRange(Max, l.Count - Max);
            Store.Set(Key, string.Join("\n", l));
            Probe.Log("ending", $"{type} vu une première fois ({l.Count} retenus)");
        }
    }
}
