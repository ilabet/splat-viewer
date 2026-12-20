// Social Splat Mobile - shared design tokens (brand palette, type scale, touch metrics).
using UnityEngine;

namespace SplatViewer.UI
{
    public static class Theme
    {
        // Surfaces
        public static readonly Color Surface       = new Color(0.11f, 0.11f, 0.13f, 0.96f);
        public static readonly Color SurfaceRaised = new Color(0.16f, 0.16f, 0.19f, 1.00f);
        public static readonly Color Card          = new Color(0.15f, 0.15f, 0.18f, 0.94f);
        public static readonly Color Fill          = new Color(0.20f, 0.20f, 0.24f, 0.92f);
        public static readonly Color Band          = new Color(0.08f, 0.08f, 0.10f, 0.78f);
        public static readonly Color Plate         = new Color(0.08f, 0.08f, 0.10f, 0.72f);
        public static readonly Color Scrim         = new Color(0.07f, 0.07f, 0.09f, 0.84f);

        // Ink
        public static readonly Color Primary       = new Color(0.96f, 0.96f, 0.98f, 1.00f);
        public static readonly Color Secondary     = new Color(0.74f, 0.74f, 0.80f, 1.00f);
        public static readonly Color Tertiary      = new Color(0.54f, 0.54f, 0.62f, 1.00f);

        // Brand accents (blush + lilac on dark grey)
        public static readonly Color Blush         = new Color(0.98f, 0.56f, 0.74f, 1.00f);
        public static readonly Color Lilac         = new Color(0.76f, 0.64f, 0.98f, 1.00f);
        public static readonly Color Accent        = Blush;
        public static readonly Color AccentFill    = Blush;

        // Type scale (px at 1080 reference width)
        public const int Title  = 38;
        public const int Body   = 30;
        public const int Small  = 24;
        public const int Tiny   = 20;
        public const int Ribbon = 18;

        // Touch & spacing metrics
        public const float Touch  = 96f;
        public const float Gutter = 32f;
        public const float Gap    = 20f;
    }
}
