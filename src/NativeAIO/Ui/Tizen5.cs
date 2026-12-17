// Version pour Tizen 5.0 (API 5), construite avec « -p:Tizen5=true ». Vide dans les autres versions.
// L'API 5 n'a pas tout ce qu'utilise l'application (écrite pour l'API 8) : les types ci-dessous portent
// le même nom que ceux de Tizen et ajoutent ce qui manque. Placés dans l'espace NativeAIO, ils passent
// avant ceux de Tizen dans tout le code de l'application, qui reste donc le même pour les deux versions.
// Coins arrondis : Ui/Corners5.cs.
#if TIZEN5
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Tizen.NUI;

namespace NativeAIO
{
    // En API 5, le troisième nombre (la profondeur) est obligatoire.
    public class Size : Tizen.NUI.Size
    {
        public Size() { }
        public Size(float w, float h, float d = 0f) : base(w, h, d) { }
    }

    public class Position : Tizen.NUI.Position
    {
        public Position() { }
        public Position(float x, float y, float z = 0f) : base(x, y, z) { }
    }

    // Recadrage, taille de décodage, masque et teinte : absents d'ImageView en API 5, mais compris par la
    // TV dans la description complète de l'image (Image, une PropertyMap). Une image qui n'en a pas besoin
    // garde le chemin ordinaire (ResourceUrl).
    public class ImageView : Tizen.NUI.BaseComponents.ImageView
    {
        string url, mask;
        FittingModeType? fitting;
        int desiredW, desiredH;
        bool? cropToMask;
        bool sync, described;
        float radius;
        Color color;

        public ImageView() { }
        public ImageView(string url) : base(url) { this.url = url; }

        public new string ResourceUrl
        {
            get => url;
            set { url = value; Apply(); }
        }

        public new bool SynchronosLoading
        {
            get => sync;
            set { sync = value; if (described) Apply(); else base.SynchronosLoading = value; }
        }

        public FittingModeType FittingMode
        {
            get => fitting ?? FittingModeType.ShrinkToFit;
            set { fitting = value; Apply(); }
        }

        public int DesiredWidth
        {
            get => desiredW;
            set { desiredW = value; Apply(); }
        }

        public int DesiredHeight
        {
            get => desiredH;
            set { desiredH = value; Apply(); }
        }

        public bool CropToMask
        {
            get => cropToMask ?? true;
            set { cropToMask = value; if (mask != null) Apply(); }
        }

        public string AlphaMaskURL
        {
            get => mask;
            set { mask = value; Apply(); }
        }

        public float CornerRadius
        {
            get => radius;
            set { if (radius == value) return; radius = value; Apply(); }
        }

        // Teinte de toute la vue : propriété « color » de Tizen, sans raccourci public en API 5.
        public Color Color
        {
            get => color ?? Color.White;
            set
            {
                color = value;
                SetProperty(GetPropertyIndex("color"), new PropertyValue(new Vector4(value.R, value.G, value.B, value.A)));
            }
        }

        void Apply()
        {
            described = !string.IsNullOrEmpty(url) && (fitting != null || desiredW > 0 || desiredH > 0 || mask != null || radius > 0);
            if (!described) { base.ResourceUrl = url ?? ""; return; }
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(url));
            if (sync) map.Add(ImageVisualProperty.SynchronousLoading, new PropertyValue(true));
            if (fitting != null) map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)fitting.Value));
            if (desiredW > 0) map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(desiredW));
            if (desiredH > 0) map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(desiredH));
            if (mask != null)
            {
                map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(mask));
                if (cropToMask != null) map.Add(ImageVisualProperty.CropToMask, new PropertyValue(cropToMask.Value));
            }
            if (radius > 0) Ui.Corners5.Round(map, radius);
            Image = map;
        }
    }

    static class Tizen5
    {
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

        // Environment.TickCount64 n'existe pas dans le .NET de Tizen 5.0.
        public static long Ticks => clock.ElapsedMilliseconds;

        // File.Move avec remplacement n'existe pas non plus.
        public static void MoveOver(string from, string to)
        {
            if (System.IO.File.Exists(to)) System.IO.File.Replace(from, to, null);
            else System.IO.File.Move(from, to);
        }

        // Adresse des points d'une image : fonction interne en API 5, qui rend un objet au lieu de l'adresse.
        public static IntPtr Pixels(PixelBuffer pb)
        {
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            object at = typeof(PixelBuffer).GetMethod("GetBuffer", Any, null, Type.EmptyTypes, null)?.Invoke(pb, null);
            if (at is IntPtr p) return p;
            object handle = at?.GetType().GetMethod("getCPtr", Any)?.Invoke(null, new[] { at });
            if (handle is HandleRef h && h.Handle != IntPtr.Zero) return h.Handle;
            throw new NotSupportedException("points de l'image illisibles");
        }

#if PROBE
        // Essais sur l'émulateur Tizen 5.0 générique (un téléphone) : il annonce une densité d'écran
        // trois fois trop forte, donc des textes trois fois trop gros. Densité d'une TV à la place.
        public static void TvDensity()
        {
            try
            {
                Tizen.System.Information.TryGetValue("http://tizen.org/feature/profile", out string profile);
                if (profile == "tv") return;
                typeof(FontClient).GetMethod("SetDpi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.Invoke(FontClient.Instance, new object[] { 69u, 69u });
            }
            catch (Exception) { }
        }
#endif
    }
}
#endif
