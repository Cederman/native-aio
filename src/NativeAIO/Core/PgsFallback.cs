using System;
using System.Collections.Generic;

namespace NativeAIO.Core
{
    // Un seul autre remux du même titre. La liste ne sert qu'à choisir
    // l'index à vérifier, jamais à décider qu'il s'agit du même montage.
    static class PgsFallback
    {
        static int Pictures(Source s, Uri server, int verified = 0)
        {
            SourceExtension info = s?.Aio;
            if (info?.Cached != true || info.Service != "aiostreams" || info.Type != "usenet"
                || info.Quality != "BluRay REMUX"
                || string.IsNullOrEmpty(info.Resolution) || s.IsInfiniteStream || s.Light
                || s.Container != "mkv" || !(s.RunTimeTicks > 0)
                || !Uri.TryCreate(s.Path, UriKind.Absolute, out Uri path)
                || path.Scheme != server.Scheme || path.Authority != server.Authority || path.UserInfo != ""
                || !path.AbsolutePath.StartsWith("/api/v1/debrid/playback/", StringComparison.Ordinal)) return 0;
            // Le fichier choisi peut n'avoir aucune piste annoncée. Son en-tête
            // a déjà confirmé toutes ses pistes, contrairement à l'autre fichier.
            if (verified > 0) return verified;
            if ((info.MediaInfoQuality != "probe" && info.MediaInfoQuality != "indexer") || s.MediaStreams == null) return 0;
            int count = 0;
            foreach (MediaStream m in s.MediaStreams)
            {
                if (m?.Type != "Subtitle" || m.IsExternal) continue;
                // L'indexeur donne souvent le nombre de pistes sans leur codec.
                if (m.Codec != "hdmv_pgs_subtitle" && m.Codec != "pgssub" && m.Codec != "pgs"
                    && !(info.MediaInfoQuality == "indexer" && string.IsNullOrEmpty(m.Codec))) return 0;
                count++;
            }
            return count;
        }

        public static string Candidate(string origin, Source current, List<Source> versions, int verified = 0)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri server)) return null;
            int count = Pictures(current, server, verified);
            if (count == 0) return null;
            string candidate = null;
            (bool different, bool probed, int tracks) best = default;
            foreach (Source s in versions)
            {
                if (s == current || s?.Path == current.Path) continue;
                int other = Pictures(s, server);
                bool probed = s?.Aio?.MediaInfoQuality == "probe";
                // L'indexeur arrondit la durée à la minute. La durée réelle
                // sera lue dans chacun des deux MKV avant tout recalage.
                int tolerance = probed && current.Aio.MediaInfoQuality == "probe" ? 3 : 60;
                if (other == 0 || current.Aio.Resolution != s.Aio.Resolution
                    || Math.Abs(s.RunTimeTicks.Value - current.RunTimeTicks.Value) > tolerance * TimeSpan.TicksPerSecond) continue;
                var rank = (other != count, probed, other);
                if (candidate != null && rank.CompareTo(best) <= 0) continue;
                best = rank;
                candidate = s.Path;
            }
            return candidate;
        }
    }
}
