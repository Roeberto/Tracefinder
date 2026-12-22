using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;

namespace Tracefinder.World
{
    public enum QuestKind
    {
        Hunt,
        Delivery,
        Challenge
    }

    // Zlecenie: sama mechanika. Fabułę dopisuje GM, a puste pole Title zastępuje nazwa rodzaju.
    public class Quest
    {
        public string Id { get; init; }
        public QuestKind Kind { get; init; }
        public string Title { get; init; }
        public string Text { get; init; }
        // Osada z tablicą, z której pochodzi zlecenie
        public string Town { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public int Level { get; init; }
        // Umiejętności, którymi da się podejść do wyzwania
        public List<SkillName> Skills { get; init; } = new();
        public int Successes { get; set; }
        public int Failures { get; set; }
        public List<SkillName> Tried { get; init; } = new();

        // Pola zleceń GM-a; puste oznaczają zwykłe zasady
        public bool FromGm { get; init; }
        public int? Dc { get; init; }
        public int? Silver { get; init; }
        public int? Experience { get; init; }
        public bool HeroPoint { get; init; }
        public string Item { get; init; }
        public GmEncounter Encounter { get; init; }

        public int CheckDc => Dc ?? Gameplay.Check.LevelDc(Level);

        public string Name => string.IsNullOrWhiteSpace(Title) ? NameOf(Kind) : Title;
        public IEnumerable<SkillName> Approaches => Skills.Where(s => !Tried.Contains(s));

        public static string NameOf(QuestKind kind)
        {
            return kind switch
            {
                QuestKind.Hunt => "Walka",
                QuestKind.Delivery => "Przesyłka",
                _ => "Wyzwanie"
            };
        }
    }
}
