using System;


namespace Tracefinder.Gameplay
{

public class Dice
{   

    static Random rnd = new Random();

    // Stałe ziarno daje powtarzalne rzuty, np. w testach
    public static void SetSeed(int seed)
    {
        rnd = new Random(seed);
    }

    // Każda kość daje najwyższy wynik (Perfect Shot)
    static bool Maximum;

    public static T AtMaximum<T>(bool maximum, Func<T> roll)
    {
        Maximum = maximum;
        try
        {
            return roll();
        }
        finally
        {
            Maximum = false;
        }
    }

    public enum DiceSize
    {
        D4,
        D6,
        D8,
        D10,
        D12,
        D20,
        D100
    }
    public static int NumerOfSides(DiceSize diceSize)
    {
        switch(diceSize)
        {
            case DiceSize.D4:
                return 4;
            case DiceSize.D6:
                return 6;
            case DiceSize.D8:
                return 8;
            case DiceSize.D10:
                return 10;
            case DiceSize.D12:
                return 12;
            case DiceSize.D20:
                return 20;
            case DiceSize.D100:
                return 100;
            default:
                throw new ArgumentException($"Unknown DiceSize: {diceSize}");           
        }
    }

    public static DiceSize SizeOf(int sides) => Enum.Parse<DiceSize>("D" + sides);

    public static int Roll(DiceSize diceSize, int diceNumber)
        {
            return Roll(NumerOfSides(diceSize), diceNumber);
        }

    // Dowolna liczba ścian, bo wzory zaklęć podają ją jako liczbę
    public static int Roll(int sides, int diceNumber)
        {
            if (Maximum)
                return sides * Math.Max(diceNumber, 0);
            int total = 0;
            for (int i = 0; i < diceNumber; i++)
            {
                total += rnd.Next(1, sides + 1);
            }
            return total;
        }
}
}