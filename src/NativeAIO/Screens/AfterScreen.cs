// « À voir ensuite » (demande de l'auteur, 2026-12-16) : à la fin d'un film, à la place du retour à
// l'écran d'avant. En haut, le titre regardé dans la rangée (image, logo, informations, résumé) :
// c'est la bannière de l'accueil en mode « suit la carte » (Ui/Hero.cs). Dessous, une rangée
// d'affiches : les titres similaires du serveur (/Items/{id}/Similar, ceux de la page d'un titre),
// sans ceux déjà vus. OK ouvre la page du titre, appui long le menu d'une carte, Retour ramène à
// l'écran d'où le film a été lancé. Rien ne se lance seul.
// Le serveur ne dit pas à quelle collection appartient un film : le film suivant d'une saga n'y est
// que s'il fait partie des titres similaires.
// Le lecteur demande la liste 3 min avant la fin et n'ouvre cet écran que si elle n'est pas vide.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Ui;
using Size = Tizen.NUI.Size;
using Item = NativeAIO.Core.Item;

namespace NativeAIO.Screens
{
    class AfterScreen : Screen
    {
        const int PW = 220, PH = 330, Step = PW + Theme.TileGap;
        const int TitleY = 600, RowY = 672;
        const int Seen = (1920 - Theme.Margin) / Step; // affiches entières à l'écran

        class Tile
        {
            public View Root, Ring, Frame;
        }

        readonly List<Item> items;
        readonly List<Tile> tiles = new List<Tile>();
        readonly HashSet<string> enriched = new HashSet<string>();
        readonly List<Animation> anims = new List<Animation>(); // gardées, sinon elles s'arrêtent
        View root, track;
        TextLabel heading;
        Hero hero;
        Guarded guard;
        CardMenu cardMenu;
        Animation scroll;
        int cur, token;
        bool shownOnce;

        AfterScreen(List<Item> items) { this.items = items; }

        // Titres à proposer après ce film ; liste vide en cas d'échec ou s'il n'y en a pas.
        public static async Task<List<Item>> Load(Item film)
        {
            var l = new List<Item>();
            Forget();
            int mine = aheadToken;
            try
            {
                ItemsResult r = await Library.Similar(film.Id);
                foreach (Item it in r?.Items ?? new Item[0])
                    if (it?.Id != null && it.Id != film.Id && it.UserData?.Played != true) l.Add(it);
                Probe.Log("after", $"{l.Count} titres à proposer sur {r?.Items?.Length ?? 0} similaires");
                // Images de l'ouverture téléchargées d'avance, pendant le générique : sans cela,
                // affiches vides et grande image après 5 s (TV, 2026-12-16).
                for (int i = 0; i < l.Count && i <= Seen; i++) ImageCache.Request(Library.Poster(l[i], PW), () => 80, _ => { });
                if (l.Count > 0)
                {
                    // Grande image préparée aussi par la TV : juste après un film, elle y mettait 6,8 s.
                    ImageCache.Request(Hero.BackdropUrl(l[0]), () => 70, path =>
                    {
                        if (path == null || mine != aheadToken) return;
                        try { ahead = Hero.Ahead(path); }
                        catch (Exception e) { Probe.Log("after", "image d'avance : " + e.GetType().Name + " " + e.Message); }
                    });
                    ImageCache.Request(Library.Logo(l[0], Hero.LogoW), () => 70, _ => { });
                }
            }
            catch (Exception e) { Probe.Log("after", "titres similaires : " + e.GetType().Name + " " + e.Message); }
            return l;
        }

        // Grande image préparée pendant le générique (Hero.Ahead) : reprise par l'écran ouvert (For),
        // ou rendue si le film est quitté avant (PlayerScreen.OnClose).
        static Hero ahead;
        static int aheadToken;
        Hero kept;

        public static void Forget()
        {
            aheadToken++;
            ahead?.Close();
            ahead = null;
        }

        // null : rien à proposer.
        public static AfterScreen For(List<Item> items)
        {
            if (items == null || items.Count == 0) return null;
            var s = new AfterScreen(items) { kept = ahead };
            ahead = null;
            aheadToken++;
            return s;
        }

        public override bool ArtBackdrop => true;

        protected override View Build()
        {
            root = new View { Size = new Size(1920, 1080), BackgroundColor = Theme.ScreenBack(Theme.Background) };
            guard = new Guarded(root);
            hero = new Hero(guard.Run, Hero.Kind.Follow)
            {
                // Arrière-plan d'après l'image changé en même temps que le titre (comme l'accueil).
                Shown = (it, ready) => { if (!Closed && Nav?.Top == this) ArtLayer.ShowWith(it, ready); else ready(null); },
            };
            root.Add(hero.Root);
            heading = new TextLabel
            {
                Position = new Position(Theme.Margin, TitleY), Size = new Size(1200, 52), PointSize = 33, TextColor = Color.White,
                FontStyle = Theme.SemiBold(), VerticalAlignment = VerticalAlignment.Center,
            };
            root.Add(heading);
            track = new View { Position = new Position(Theme.Margin, RowY), Size = new Size(items.Count * Step, PH) };
            root.Add(track);
            for (int i = 0; i < items.Count; i++) tiles.Add(MakeTile(i));
            cardMenu = new CardMenu(this, guard.Run);
            root.Add(cardMenu.View);
            return root;
        }

        Tile MakeTile(int i)
        {
            var t = new Tile
            {
                Root = new View
                {
                    Position = new Position(i * Step, 0), Size = new Size(PW, PH),
                    PivotPoint = Tizen.NUI.PivotPoint.Center, PositionUsesPivotPoint = false,
                },
                Ring = Theme.FocusRing(PW, PH, Theme.RadiusSmall),
                Frame = new View { Size = new Size(PW, PH), BackgroundColor = Theme.Placeholder }.Rounded(Theme.RadiusSmall),
            };
            t.Ring.Position = new Position(-Theme.RingOut, -Theme.RingOut);
            t.Ring.Hide();
            t.Root.Add(t.Ring);
            t.Root.Add(t.Frame);
            track.Add(t.Root);
            return t;
        }

        // Affiches confiées à la TV après la grande image, pour ne pas la retarder. Elle est en plus
        // préparée pendant le générique (Hero.Ahead) : prête en 76 ms au lieu de 6,8 s (TV, 2026-12-16).
        const int PosterWaitMs = 600;
        Timer posters; // gardé dans un champ, sinon il s'arrête

        void LoadPosters()
        {
            posters = new Timer(PosterWaitMs);
            posters.Tick += (s, e) =>
            {
                guard.Run("AfterPosters", () =>
                {
                    if (Closed) return;
                    Release(); // la bannière a demandé son image depuis : celle-ci ne sert plus
                    for (int i = 0; i < tiles.Count; i++) LoadPoster(i);
                });
                return false;
            };
            posters.Start();
        }

        void Release()
        {
            kept?.Close();
            kept = null;
        }

        void LoadPoster(int i)
        {
            Item it = items[i];
            Tile t = tiles[i];
            ImageCache.Request(Library.Poster(it, PW), () => Closed ? int.MaxValue : Math.Abs(i - cur), path => guard.Run("AfterPoster", () =>
            {
                if (Closed) return;
                View v = Pictures.Cover(path, PW, PH, out ImageView img);
                if (v == null) { t.Frame.Add(Pictures.NoArt(Library.Title(it), PW, PH)); return; }
                img.Rounded(Theme.RadiusSmall);
                t.Frame.Add(v);
            }));
        }

        public override void ApplyTexts()
        {
            heading.Text = Lang.T("after.title");
            hero?.RefreshTexts();
        }

        public override void OnShow()
        {
            if (shownOnce) { ArtLayer.Show(hero.Current); return; }
            shownOnce = true;
            Light(cur, true);
            FollowTitle();
            LoadPosters();
        }

        // ---- Focus ----

        void Light(int i, bool on)
        {
            Tile t = tiles[i];
            if (on) { t.Root.RaiseToTop(); t.Ring.Show(); } else t.Ring.Hide();
            var a = new Animation(Theme.Slide);
            float s = on ? Theme.Grow : 1f;
            a.AnimateTo(t.Root, "Scale", new Vector3(s, s, 1f), Theme.Ease());
            a.Play();
            anims.Add(a);
            if (anims.Count > 6) anims.RemoveAt(0);
        }

        void Move(int to)
        {
            if (to < 0 || to >= items.Count) { App.Current.KeyIgnored(); return; }
            Light(cur, false);
            cur = to;
            Light(cur, true);
            int first = Math.Max(0, Math.Min(cur - Seen / 2, items.Count - Seen));
            scroll?.Stop();
            scroll = new Animation(Theme.Slide);
            scroll.AnimateTo(track, "PositionX", (float)(Theme.Margin - first * Step), Theme.Ease());
            scroll.Play();
            FollowTitle();
        }

        static bool HasBackdrop(Item it) => it.BackdropImageTags != null && it.BackdropImageTags.Length > 0;

        Item Near(int i) => i >= 0 && i < items.Count && HasBackdrop(items[i]) ? items[i] : null;

        // Une liste peut ne donner que l'affiche : la fiche du titre, demandée une fois, apporte
        // l'image de fond (le logo et les genres sont demandés par la bannière elle-même).
        async void FollowTitle()
        {
            int t = ++token;
            Item it = items[cur];
            if (!HasBackdrop(it) && enriched.Add(it.Id))
            {
                try { it.BackdropImageTags = (await Library.Details(it.Id))?.BackdropImageTags; }
                catch (Exception e) { Probe.Log("after", "fiche : " + e.Message); }
                if (Closed || t != token) return;
            }
            guard.Run("AfterFollow", () => hero.Follow(it, Near(cur - 1), Near(cur + 1)));
        }

        // ---- Touches ----

        public override bool OnKey(string key)
        {
            bool done = true;
            guard.Run("Key " + key, () =>
            {
                if (cardMenu.Key(key)) return;
                switch (key)
                {
                    case "Left": Move(cur - 1); break;
                    case "Right": Move(cur + 1); break;
                    case "Up":
                    case "Down": App.Current.KeyIgnored(); break;
                    case "Return":
                    case "KP_Enter":
                        Item it = items[cur];
                        cardMenu.Press(it, () => Nav.Push(ItemScreen.For(it)), tiles[cur].Frame);
                        break;
                    default: done = false; break;
                }
            });
            return done;
        }

        public override bool OnKeyUp(string key) => cardMenu.KeyUp(key);
        public override bool OnBack() => cardMenu.Back();
        public override void OnHide() => cardMenu?.Hide();

        public override void OnClose()
        {
            token++;
            scroll?.Stop();
            posters?.Stop();
            Release();
            hero?.Close();
            hero = null;
            guard.Stop();
        }
    }
}
