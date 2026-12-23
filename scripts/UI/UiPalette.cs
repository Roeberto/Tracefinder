using Godot;

namespace Tracefinder.UI
{
    // Kolory interfejsu dla elementów budowanych w kodzie; te same co w motywie
    public static class UiPalette
    {
        public static readonly Color Text = new("f3e9d2");
        public static readonly Color Muted = new("a7abc4");
        public static readonly Color Accent = new("ffbf5a");
        public static readonly Color Panel = new("171c2e");
        public static readonly Color Selected = new("7a4526");
        // Do znaczników [color] w opisach i dzienniku
        public const string Good = "#a8d86a";
        public const string Bad = "#ff7a5c";
        public const string Heading = "#ffbf5a";
    }
}
