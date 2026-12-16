// Écran de veille (demande de l'auteur, 2026-12-16) : après 15 min sans touche, les titres à la une
// défilent en plein écran (image de fond toujours en mouvement, logo, informations, heure), y compris
// par-dessus un film en pause. N'importe quelle touche ramène à l'écran d'avant, sans autre effet : le
// film reste en pause. Réglage « Écran de veille » (Interface), gardé sur la TV, oui par défaut.
// - Jamais pendant une lecture (film, bande-annonce en plein écran), sur l'écran de la TV en direct, ni
//   avant d'être connecté. Les 15 min repartent de zéro à la fin de la lecture.
// - Posé au-dessus des écrans et de la barre latérale, sous la fenêtre d'un rappel du direct, qui se voit
//   donc toujours.
// - Rien ne se voit tant que la première image n'est pas prête ; serveur muet : nouvel essai après 1 min.
// - Textes et heure déplacés de quelques pixels à chaque titre, pour ne pas marquer la dalle.
// - Veille affichée : écrans et arrière-plan de dessous écartés de l'écran (écartés plutôt que cachés :
//   un champ de saisie garde son focus).
//   Fluidité pas établie : le compteur d'images par seconde varie autant sans la veille.
// Non vérifié sur la TV : si la veille de la TV elle-même vient avant.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using NativeAIO.Screens;
using Size = Tizen.NUI.Size;
using Item = NativeAIO.Core.Item;

namespace NativeAIO.Ui
{
    class Ambient
    {
        const int IdleMs = 15 * 60000, RetryMs = 60000, CheckMs = 5000;
        // Durées réglées par l'auteur sur la TV, à la télécommande (2026-12-16).
        const int HoldMs = 9800;       // titre affiché ; le suivant se prépare ensuite (1 à 2 s), puis le remplace
        const int SettleMs = 500;      // image prête : le fondu attend, pour ne pas tomber pendant qu'elle est confiée à l'affichage
        const int MoveMs = 23600;      // plus long que le titre à l'écran : l'image ne s'arrête jamais
        const int CrossMs = 2000;      // fondu d'une image à l'autre
        const int EnterMs = 3200;      // avec l'arrivée du logo, qui suit l'image
        const int ImageWaitMs = 8000;  // image jamais prête : titre suivant
        const int RepeatMs = 700;      // touche restée enfoncée après avoir fermé la veille
        const int RisePx = 48, DriftPx = 40; // logo : monte en arrivant, puis glisse lentement

        // Mouvements de l'image, l'un après l'autre (« trop statique » avec un simple grossissement de
        // 8 % ; l'auteur, 2026-12-16) : grossissement et décalage en px, au départ et à l'arrivée. Le
        // décalage reste sous ce que le grossissement fait déborder (960 px × (échelle - 1) de chaque
        // côté, 540 en hauteur) : jamais de bord visible.
        static readonly (float S0, int X0, int Y0, float S1, int X1, int Y1)[] Moves =
        {
            (1.03f, 0, 0, 1.22f, -90, 40),      // avance vers la droite
            (1.16f, 130, 0, 1.16f, -130, 0),    // glisse vers la droite
            (1.24f, -80, -50, 1.04f, 0, 0),     // recule
            (1.16f, -130, 30, 1.16f, 130, -30), // glisse vers la gauche
            (1.03f, 0, 0, 1.22f, 90, 50),       // avance vers la gauche
        };
        const int LogoW = 640, LogoH = 200, TextW = 1100, ShiftStep = 12;

        class Slide
        {
            public View Pic, Texts;
            public Animation Move;
        }

        readonly Navigator nav;
        readonly Action<bool> aside;   // écarte (true) puis remet ce qui est dessous
        public readonly View View;
        readonly View pics, texts;
        readonly TextLabel clock;
        readonly Timer check;          // gardés dans des champs, sinon ils s'arrêtent
        Timer hold, imageWait, settle;
        Animation fade, cross;

        List<Item> items;
        readonly HashSet<string> detailed = new HashSet<string>();
        Slide front, coming;
        int index, shown, misses, token, lastAt = Environment.TickCount;
        bool working, paused;          // working : préparation ou affichage en cours
        Screen covered;                // écran de dessous, prévenu de la fin
        string wakeKey;
        int wakeAt;

        public bool IsOpen { get; private set; }

        public Ambient(Navigator nav, Action<bool> aside)
        {
            this.nav = nav;
            this.aside = aside;
            View = new View { Size = new Size(1920, 1080), BackgroundColor = Color.Black, Opacity = 0f };
            pics = new View { Size = new Size(1920, 1080) };
            View.Add(pics);
            View.Add(Gradient.Make(new Position(0, 540), new Size(1920, 540), false, t => 0.88f * (float)Math.Pow(t, 1.2)));
            View.Add(Gradient.Make(new Position(0, 0), new Size(1920, 200), false, t => 0.45f * (1 - t)));
            texts = new View { Size = new Size(1920, 1080) };
            View.Add(texts);
            clock = new TextLabel
            {
                Size = new Size(400, 80), PointSize = Theme.SizeHuge, TextColor = Theme.White(0.9f),
                HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center,
            };
            View.Add(clock);
            View.Hide();
            check = new Timer(CheckMs);
            check.Tick += (s, e) => { Guard("Check", Check); return true; };
            check.Start();
        }

        // Une erreur ici ferme la veille, sans gêner l'écran de dessous.
        void Guard(string where, Action run)
        {
            try { run(); }
            catch (Exception e)
            {
                Probe.Log("error", "veille, " + where + " : " + e.GetType().Name + " : " + e.Message);
                Crash.Note("caught " + e.GetType().Name);
                try { Stop(false); } catch (Exception) { }
            }
        }

        // ---- Touches et vie de l'application ----

        // Touche enfoncée : vrai si la veille la prend (elle était affichée, ou la touche qui l'a
        // fermée est restée enfoncée).
        public bool Key(string key)
        {
            int now = Environment.TickCount;
            lastAt = now;
            if (wakeKey == key && now - wakeAt < RepeatMs) { wakeAt = now; return true; }
            wakeKey = null;
            if (!working) return false;
            bool seen = IsOpen;
            Guard("Key", () => Stop(true));
            if (!seen) return false; // encore en préparation : la touche garde son effet
            wakeKey = key;
            wakeAt = now;
            return true;
        }

        // Relâchement : vrai s'il appartient à la touche qui a fermé la veille.
        public bool KeyUp(string key)
        {
            if (wakeKey != key) return false;
            wakeKey = null;
            return true;
        }

        // Quelqu'un est là (écran changé, saisie au clavier, touche d'un rappel).
        public void Touch() { lastAt = Environment.TickCount; }

        public void ScreenChanged()
        {
            Touch();
            if (working) Guard("Screen", () => Stop(true));
        }

        // Application en arrière-plan : plus rien à montrer.
        public void Pause(bool on)
        {
            paused = on;
            Touch();
            if (on && working) Guard("Pause", () => Stop(false));
        }

        // Écran où la veille peut venir : pas de lecture en cours.
        static bool Allowed(Screen top)
        {
            if (top == null || Session.Token == null || Session.UserId == null) return false;
            if (top is PlayerScreen p) return p.AtRest;
            if (top is TrailerScreen t) return t.AtRest;
            return !(top is LiveScreen || top is StartScreen || top is ServerScreen || top is SignInScreen
                || top is QuickConnectScreen || top is WhoScreen || top is ReportScreen);
        }

        void Check()
        {
            if (IsOpen) clock.Text = DateTime.Now.ToString("HH:mm");
            if (paused || !Prefs.Ambient || !Allowed(nav.Top))
            {
                Touch();
                if (working) Stop(true);
                return;
            }
            if (!working && Environment.TickCount - lastAt >= IdleMs) Start();
        }

        // Sonde : veille demandée tout de suite, aux mêmes conditions.
        public string ProbeStart()
        {
            if (working) return "déjà en cours";
            if (!Prefs.Ambient) return "réglage éteint";
            if (!Allowed(nav.Top)) return "pas sur cet écran (" + nav.Top?.GetType().Name + ")";
            Guard("Start", Start);
            return "ok";
        }

        // ---- Défilement ----

        async void Start()
        {
            fade?.Stop();
            fade = null;
            Clear(); // reste d'une veille qui finissait de s'effacer
            working = true;
            int t = ++token;
            List<Item> l = null;
            try { l = await HomeScreen.Featured(); }
            catch (Exception e) { Probe.Log("ambient", "titres : " + e.GetType().Name + " " + e.Message); }
            if (t != token) return;
            if (l == null || l.Count == 0) { GiveUp("aucun titre"); return; }
            items = l;
            index = -1;
            shown = misses = 0;
            View.Opacity = 0f;
            View.Show(); // invisible, mais posée : les images se décodent
            Next(t);
        }

        void GiveUp(string why)
        {
            Probe.Log("ambient", "pas de veille : " + why);
            Stop(false);
            lastAt = Environment.TickCount - IdleMs + RetryMs;
        }

        // Prépare le titre suivant ; il remplace l'autre dès que son image est prête.
        async void Next(int t)
        {
            index = (index + 1) % items.Count;
            Item it = items[index];
            if (detailed.Add(it.Id))
            {
                // Logo et genres, absents des listes (LECONS.md).
                try { Hero.Merge(it, await Library.Details(it.Id)); }
                catch (Exception) { detailed.Remove(it.Id); }
                if (t != token) return;
            }
            string url = Hero.BackdropUrl(it);
            if (url == null) { Miss(t); return; }
            string logo = Library.Logo(it, LogoW), logoPath = null, path = null;
            int wait = logo == null ? 1 : 2;
            void Got() { if (--wait == 0 && t == token) Guard("Slide", () => Prepare(t, it, path, logoPath)); }
            ImageCache.Request(url, () => t == token ? 60 : int.MaxValue, p => { path = p; Got(); });
            if (logo != null) ImageCache.Request(logo, () => t == token ? 60 : int.MaxValue, p => { logoPath = p; Got(); });
        }

        // Titre sans image : le suivant, sauf si aucun n'en a.
        void Miss(int t)
        {
            if (++misses < items.Count) { Later(1000, t); return; }
            misses = 0;
            if (!IsOpen) GiveUp("aucune image"); else Later(RetryMs, t);
        }

        void Later(int ms, int t)
        {
            hold?.Stop();
            hold = new Timer((uint)ms);
            hold.Tick += (s, e) => { if (t == token) Guard("Next", () => Next(t)); return false; };
            hold.Start();
        }

        void Prepare(int t, Item it, string path, string logoPath)
        {
            View pic = Pictures.Cover(path, 1920, 1080, out ImageView img);
            if (pic == null) { Miss(t); return; }
            pic.Opacity = 0f;
            pic.PivotPoint = Tizen.NUI.PivotPoint.Center;
            pic.PositionUsesPivotPoint = false;
            pics.Add(pic);
            var s = coming = new Slide { Pic = pic, Texts = Texts(it, logoPath) };
            texts.Add(s.Texts);
            bool done = false;
            void Ready(bool ok)
            {
                if (done || t != token || coming != s) return;
                done = true;
                imageWait?.Stop();
                coming = null;
                if (ok) { misses = 0; if (IsOpen) Settle(s, t); else Swap(s, t); }
                else { Drop(s); Probe.Log("ambient", "image jamais prête"); Miss(t); }
            }
            imageWait?.Stop();
            imageWait = new Timer(ImageWaitMs);
            imageWait.Tick += (o, e) => { Guard("ImageWait", () => Ready(false)); return false; };
            imageWait.Start();
            // Déjà prête : le signal est déjà passé (LECONS.md).
            if (img.LoadingStatus == ImageView.LoadingStatusType.Ready) Ready(true);
            else img.ResourceReady += (o, e) => Guard("ImageReady", () => { if (!done && t == token) Ready(img.LoadingStatus == ImageView.LoadingStatusType.Ready); });
        }

        void Settle(Slide s, int t)
        {
            coming = s; // rendu par Clear si la veille se ferme entre-temps
            settle?.Stop();
            settle = new Timer(SettleMs);
            settle.Tick += (o, e) =>
            {
                if (t == token && coming == s) Guard("Swap", () => { coming = null; Swap(s, t); });
                return false;
            };
            settle.Start();
        }

        // Logo (ou titre) et informations, en bas à gauche.
        static View Texts(Item it, string logoPath)
        {
            var box = new View { Size = new Size(TextW, 300), Opacity = 0f };
            box.Add(new TextLabel
            {
                Position = new Position(0, 250), Size = new Size(TextW, 40), PointSize = Theme.SizeHeading, TextColor = Theme.Text,
                VerticalAlignment = VerticalAlignment.Center, Ellipsis = true, Text = Hero.MetaOf(it),
            });
            if (logoPath != null)
            {
                Pictures.ImageSize(logoPath, out int nw, out int nh);
                if (nw > 0 && nh > 0)
                {
                    float k = Math.Min(1f, Math.Min((float)LogoW / nw, (float)LogoH / nh));
                    int w = Math.Max(1, (int)(nw * k)), h = Math.Max(1, (int)(nh * k));
                    ImageView v = Pictures.Decoded(logoPath, w, h);
                    if (v != null)
                    {
                        v.Position = new Position(0, 226 - h);
                        box.Add(v);
                        return box;
                    }
                }
            }
            box.Add(new TextLabel
            {
                Position = new Position(0, 26), Size = new Size(TextW, 200), PointSize = Theme.SizeHuge, TextColor = Color.White,
                MultiLine = true, Ellipsis = true, VerticalAlignment = VerticalAlignment.Bottom, Text = Library.Title(it),
            });
            return box;
        }

        void Swap(Slide s, int t)
        {
#if PROBE
            // Plus long temps entre deux images : depuis la fin du fondu précédent, puis pendant ce fondu.
            if (IsOpen) Probe.Log("ambient", $"titre {shown + 1} : plus long blocage avant le fondu {Measure.TakeGap()} ms, {Measure.Memory()}");
#endif
            Slide old = front;
            front = s;
            int shift = shown++ % 4 * ShiftStep;
            int textX = Theme.Margin + shift, textY = 1080 - Theme.Top - 300 - shift;
            int clockX = 1920 - Theme.Margin - 400 - shift, clockY = Theme.Top - 12 + shift;
            s.Texts.Position = new Position(textX, textY);
            s.Pic.RaiseToTop();
            var m = Moves[(shown - 1) % Moves.Length];
            s.Pic.Scale = new Vector3(m.S0, m.S0, 1f);
            s.Pic.Position = new Position(m.X0, m.Y0);
            s.Move = new Animation(MoveMs) { DefaultAlphaFunction = new AlphaFunction(AlphaFunction.BuiltinFunctions.Linear) };
            if (m.S1 != m.S0) s.Move.AnimateTo(s.Pic, "Scale", new Vector3(m.S1, m.S1, 1f));
            s.Move.AnimateTo(s.Pic, "PositionX", (float)m.X1);
            s.Move.AnimateTo(s.Pic, "PositionY", (float)m.Y1);
            s.Move.AnimateTo(s.Texts, "PositionX", (float)(textX + DriftPx));
            s.Move.Play();
            if (!IsOpen)
            {
                s.Pic.Opacity = s.Texts.Opacity = 1f;
                clock.Position = new Position(clockX, clockY);
                Open();
            }
            else
            {
                s.Texts.PositionY = textY + RisePx;
                var a = new Animation(EnterMs);
                a.AnimateTo(s.Pic, "Opacity", 1f, 0, CrossMs);
                a.AnimateTo(s.Texts, "Opacity", 1f, CrossMs / 2, CrossMs + 300);
                a.AnimateTo(s.Texts, "PositionY", (float)textY, CrossMs / 2, EnterMs, Theme.Ease());
                if (old != null) a.AnimateTo(old.Texts, "Opacity", 0f, 0, CrossMs / 2);
                a.AnimateTo(clock, "PositionX", (float)clockX, 0, CrossMs, Theme.Ease());
                a.AnimateTo(clock, "PositionY", (float)clockY, 0, CrossMs, Theme.Ease());
                a.Finished += (o, e) =>
                {
#if PROBE
                    Probe.Log("ambient", $"fondu : plus long blocage {Measure.TakeGap()} ms");
#endif
                    if (old != null && t == token) Guard("Crossed", () => Drop(old));
                };
                cross = a;
                a.Play();
            }
            if (items.Count > 1) Later(HoldMs, t);
        }

        void Open()
        {
            IsOpen = true;
            clock.Text = DateTime.Now.ToString("HH:mm");
            covered = nav.Top;
#if PROBE
            Measure.TakeGap();
#endif
            Probe.Log("ambient", $"veille affichée sur {covered?.GetType().Name}, {items.Count} titres");
            FadeTo(1f, 1000, () =>
            {
                if (!IsOpen) return;
                aside(true);
                View.BackgroundColor = Color.Transparent; // caché par les images : une couche de moins à dessiner
            });
            covered?.OnCovered(true); // bande-annonce et bannière de l'accueil arrêtées dessous
        }

        // Fin de la veille : fondu court, ou tout de suite (arrière-plan, erreur).
        void Stop(bool soft)
        {
            token++;
            working = false;
            aside(false);
            hold?.Stop();
            imageWait?.Stop();
            settle?.Stop();
            bool was = IsOpen;
            IsOpen = false;
            Screen under = covered;
            covered = null;
            if (was) Probe.Log("ambient", $"fin de la veille, {shown} titres montrés");
            if (was && soft) FadeTo(0f, Theme.Fade, Clear); else { fade?.Stop(); fade = null; Clear(); }
            if (was && under != null && !under.Closed && nav.Top == under) under.OnCovered(false);
        }

        void FadeTo(float to, int ms, Action then)
        {
            fade?.Stop();
            var a = new Animation(ms);
            a.AnimateTo(View, "Opacity", to);
            a.Finished += (o, e) =>
            {
                if (fade != a) return;
                fade = null;
                if (then != null) Guard("Faded", then);
            };
            fade = a;
            a.Play();
        }

        void Clear()
        {
            if (working) return; // repartie entre-temps
            View.Hide();
            View.BackgroundColor = Color.Black;
            cross?.Stop();
            cross = null;
            Drop(coming);
            Drop(front);
            coming = front = null;
            // Titre encore en train de sortir.
            while (pics.ChildCount > 0) { View v = pics.GetChildAt(0); v.Unparent(); v.Dispose(); }
            while (texts.ChildCount > 0) { View v = texts.GetChildAt(0); v.Unparent(); v.Dispose(); }
        }

        static void Drop(Slide s)
        {
            if (s == null) return;
            s.Move?.Stop();
            s.Pic.Unparent();
            s.Pic.Dispose();
            s.Texts.Unparent();
            s.Texts.Dispose();
        }
    }
}
