using System.Collections.Generic;
using Godot;

namespace Tracefinder.UI
{
    // Krótkie efekty dźwiękowe. Wyłącznik zapisuje się w ustawieniach gracza, poza zapisem kampanii.
    public static class Sound
    {
        private const string SettingsPath = "user://settings.cfg";
        private static readonly Dictionary<string, AudioStream> Streams = new();
        private static bool? _enabled;

        public static bool Enabled
        {
            get
            {
                if (_enabled == null)
                {
                    ConfigFile settings = new();
                    _enabled = settings.Load(SettingsPath) != Error.Ok || settings.GetValue("audio", "effects", true).AsBool();
                }
                return _enabled.Value;
            }
            set
            {
                _enabled = value;
                ConfigFile settings = new();
                settings.Load(SettingsPath);
                settings.SetValue("audio", "effects", value);
                settings.Save(SettingsPath);
            }
        }

        // Odtwarzacz znika sam po zakończeniu dźwięku albo razem ze sceną
        public static void Play(Node owner, string name)
        {
            if (!Enabled || !owner.IsInsideTree())
                return;

            if (!Streams.TryGetValue(name, out AudioStream stream))
            {
                stream = GD.Load<AudioStream>($"res://assets/sounds/{name}.wav");
                Streams[name] = stream;
            }
            if (stream == null)
                return;

            AudioStreamPlayer player = new() { Stream = stream, PitchScale = (float)GD.RandRange(0.95, 1.05) };
            player.Finished += player.QueueFree;
            owner.AddChild(player);
            player.Play();
        }

        // Dźwięk dobierany po wpisie w dzienniku, bo dziennik opisuje każde zdarzenie walki. Null oznacza ciszę.
        public static string ForLogLine(string line)
        {
            if (line.StartsWith("Drużyna wygrywa"))
                return "victory";
            if (line.StartsWith("Drużyna przegrywa"))
                return "defeat";
            if (line.EndsWith(" ginie.") || line.EndsWith("pada nieprzytomny."))
                return "fall";
            if (line.Contains(" leczy ") || line.Contains(" odzyskuje ") || line.Contains(" opatruje rany"))
                return "heal";
            if (line.Contains(" rzuca "))
                return "spell";
            if (line.Contains(" atakuje "))
            {
                if (!line.Contains("obrażenia:"))
                    return "miss";
                return line.Contains("krytyczny sukces") ? "crit" : "hit";
            }
            return line.Contains(" idzie ") || line.EndsWith(" robi krok.") ? "step" : null;
        }
    }
}
