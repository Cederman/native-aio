// Coins arrondis pour Tizen 5.0 (API 5), où View.CornerRadius n'existe pas. Vide dans les autres versions.
// La TV accepte un dessin sur mesure (« shader ») pour une image : celui-ci l'affiche comme d'habitude,
// en rendant transparent ce qui dépasse de l'arrondi. Le calcul se fait à l'affichage, à la taille du
// moment : rien à préparer, et l'arrondi suit une vue qui change de taille.
// - Image : le dessin est ajouté à sa description (ImageView.CornerRadius de Ui/Tizen5.cs).
// - Fond de couleur : remplacé par une petite image blanche teintée, dessinée de la même façon. Chaque
//   changement de couleur remet un fond ordinaire : il est refait aussitôt (événement PropertySet).
#if TIZEN5
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NativeAIO.Core;
using Path = System.IO.Path;

namespace NativeAIO.Ui
{
    static class Corners5
    {
        // Position du point dans l'image affichée, en pixels depuis son centre (vAt), et demi-taille.
        const string Vertex = @"
attribute mediump vec2 aPosition;
uniform highp mat4 uMvpMatrix;
uniform highp vec3 uSize;
uniform mediump vec4 pixelArea;
uniform highp vec2 offset;
uniform highp vec2 size;
uniform mediump vec4 offsetSizeMode;
uniform mediump vec2 origin;
uniform mediump vec2 anchorPoint;
varying mediump vec2 vTexCoord;
varying highp vec2 vAt;
varying highp vec2 vHalf;
void main()
{
  highp vec2 s = mix(uSize.xy * size, size, offsetSizeMode.zw);
  highp vec2 o = mix(offset, offset / uSize.xy, offsetSizeMode.xy);
  vAt = aPosition * s;
  vHalf = s * 0.5;
  vTexCoord = pixelArea.xy + pixelArea.zw * (aPosition + vec2(0.5));
  gl_Position = uMvpMatrix * vec4((aPosition + anchorPoint) * s + (o + origin) * uSize.xy, 0.0, 1.0);
}";

        // RADIUS : rayon en pixels. Bord adouci sur un pixel.
        // Lignes en « # » à part : en début de ligne, le compilateur C# les prendrait pour les siennes.
        const string Fragment = "#ifdef GL_FRAGMENT_PRECISION_HIGH\nprecision highp float;\n#else\nprecision mediump float;\n#endif" + @"
varying mediump vec2 vTexCoord;
varying vec2 vAt;
varying vec2 vHalf;
uniform sampler2D sTexture;
uniform lowp vec4 uColor;
uniform lowp vec3 mixColor;
uniform lowp float preMultipliedAlpha;
void main()
{
  float r = min(RADIUS, min(vHalf.x, vHalf.y));
  vec2 d = max(abs(vAt) - vHalf + vec2(r), vec2(0.0));
  float seen = clamp(r - length(d) + 0.5, 0.0, 1.0);
  lowp vec4 c = texture2D(sTexture, vTexCoord) * uColor * vec4(mixColor, 1.0);
  gl_FragColor = vec4(c.rgb * mix(1.0, seen, preMultipliedAlpha), c.a * seen);
}";

        // Ajoute le dessin arrondi à la description d'une image. La TV ne transmet la partie à montrer
        // (pixelArea) que si elle diffère de l'image entière ; sinon le dessin garde celle d'une image
        // précédente (images zoomées, affiches d'une seule couleur). Donnée ici à un cheveu près.
        public static void Round(PropertyMap image, float radius)
        {
            image.Add(Visual.Property.Shader, new PropertyValue(Shader(radius)));
            image.Add(ImageVisualProperty.PixelArea, new PropertyValue(new Vector4(0f, 0f, 1f, 0.9999f)));
        }

        static PropertyMap Shader(float radius)
        {
            string r = Math.Max(0f, radius).ToString("0.0#", CultureInfo.InvariantCulture);
            var map = new PropertyMap();
            map.Add(Visual.ShaderProperty.VertexShader, new PropertyValue(Vertex));
            map.Add(Visual.ShaderProperty.FragmentShader, new PropertyValue(Fragment.Replace("RADIUS", r)));
            map.Add(Visual.ShaderProperty.ShaderHints, new PropertyValue((int)Tizen.NUI.Shader.Hint.Value.OUTPUT_IS_TRANSPARENT));
            return map;
        }

        class State { public float Radius; public Color Color; public bool Busy; }
        static readonly ConditionalWeakTable<View, State> states = new ConditionalWeakTable<View, State>();

        public static void Set(View view, float radius)
        {
            if (view is ImageView img) img.CornerRadius = radius;
            if (states.TryGetValue(view, out State s)) s.Radius = radius;
            else
            {
                states.Add(view, s = new State { Radius = radius });
                view.PropertySet += OnSet;
            }
            s.Color = Plain(view) ?? s.Color;
            Paint(view, s);
        }

        static void OnSet(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != "BackgroundColor" || !(sender is View view)) return;
            if (!states.TryGetValue(view, out State s) || s.Busy) return;
            Color c = Plain(view);
            if (c == null) return; // même couleur redonnée : le fond arrondi est resté en place
            s.Color = c;
            Paint(view, s);
        }

        // Couleur du fond ordinaire de la vue ; null si elle n'en a pas (ou si c'est déjà le fond arrondi).
        static Color Plain(View view)
        {
            int type = -1;
            PropertyValue t = view.Background?.Find(Visual.Property.Type);
            if (t == null || !t.Get(out type) || type != (int)Visual.Type.Color) return null;
            return view.BackgroundColor;
        }

        static void Paint(View view, State s)
        {
            if (s.Color == null) return;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(White()));
            map.Add(Visual.Property.MixColor, new PropertyValue(new Vector4(s.Color.R, s.Color.G, s.Color.B, s.Color.A)));
            Round(map, s.Radius);
            s.Busy = true;
            try { view.Background = map; } finally { s.Busy = false; }
        }

        // Fond en dégradé arrondi : dégradé écrit dans une bande de 128 points, étirée sur la vue.
        public static PropertyMap Gradient(bool horizontal, Func<float, float> alpha, Color color, float radius)
        {
            const int N = 128;
            var px = new byte[N * 4];
            uint hash = 2166136261;
            for (int i = 0; i < N; i++)
            {
                px[i * 4] = Byte(color.R); px[i * 4 + 1] = Byte(color.G); px[i * 4 + 2] = Byte(color.B);
                px[i * 4 + 3] = Byte(alpha(i / (float)(N - 1)));
                for (int k = 0; k < 4; k++) hash = (hash ^ px[i * 4 + k]) * 16777619;
            }
            string path = Path.Combine(Dir(), "fade-" + (horizontal ? "h" : "v") + hash.ToString("x8") + ".png");
            if (!File.Exists(path)) Png.Write(path, horizontal ? N : 1, horizontal ? 1 : N, 4, px);
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(path));
            Round(map, radius);
            return map;
        }

        static byte Byte(float a) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, a)));

        static string white;
        static ImageView keep; // garde l'image blanche en mémoire : les fonds suivants s'affichent sans attendre

        static string White()
        {
            if (white != null) return white;
            white = Path.Combine(Dir(), "white.png");
            if (!File.Exists(white))
            {
                var px = new byte[4 * 4 * 3];
                for (int i = 0; i < px.Length; i++) px[i] = 255;
                Png.Write(white, 4, 4, 3, px);
            }
            keep = new ImageView(white) { Size = new Size(1, 1), Position = new Position(-10, -10) };
            Window.Instance.Add(keep);
            return white;
        }

        static string dir;
        static string Dir()
        {
            if (dir != null) return dir;
            dir = Path.Combine(Tizen.Applications.Application.Current.DirectoryInfo.Cache, "corners");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
#endif
