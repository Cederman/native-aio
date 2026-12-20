using System;
using System.Collections.Generic;

namespace NativeAIO.Core
{
    // Un seul autre remux du même épisode. La liste ne sert qu'à choisir
    // l'index à vérifier, jamais à décider qu'il s'agit du même montage.
    static class PgsFallback
    {
        static int Pictures(Source s, Uri server)
        {
            SourceExtension info = s?.Aio;
            if (info?.Cached != true || info.Service != "aiostreams" || info.Type != "usenet"
                || (info.MediaInfoQuality != "probe" && info.MediaInfoQuality != "indexer")
                || info.Quality != "BluRay REMUX"
                || string.IsNullOrEmpty(info.Resolution) || s.IsInfiniteStream || s.Light
                || s.Container != "mkv" || !(s.RunTimeTicks > 0) || s.MediaStreams == null
                || !Uri.TryCreate(s.Path, UriKind.Absolute, out Uri path)
                || path.Scheme != server.Scheme || path.Authority != server.Authority || path.UserInfo != ""
                || !path.AbsolutePath.StartsWith("/api/v1/debrid/playback/", StringComparison.Ordinal)) return 0;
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

        public static string Candidate(string origin, Source current, List<Source> versions)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri server)) return null;
            int count = Pictures(current, server);
            if (count == 0) return null;
            string candidate = null;
            (bool probed, bool different, int tracks) best = default;
            foreach (Source s in versions)
            {
                if (s == current || s?.Path == current.Path) continue;
                int other = Pictures(s, server);
                bool probed = s?.Aio?.MediaInfoQuality == "probe";
                // L'indexeur arrondit la durée à la minute. La durée réelle
                // sera lue dans chacun des deux MKV avant tout recalage.
                int tolerance = probed && current.Aio.MediaInfoQuality == "probe" ? 1 : 60;
                if (other == 0 || current.Aio.Resolution != s.Aio.Resolution
                    || Math.Abs(s.RunTimeTicks.Value - current.RunTimeTicks.Value) > tolerance * TimeSpan.TicksPerSecond) continue;
                var rank = (probed, other != count, other);
                if (candidate != null && rank.CompareTo(best) <= 0) continue;
                best = rank;
                candidate = s.Path;
            }
            return candidate;
        }
    }
}
