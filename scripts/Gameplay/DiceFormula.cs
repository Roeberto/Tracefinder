using System;
using System.Collections.Generic;
using System.Globalization;

namespace Tracefinder.Gameplay
{
    // Wzory z danych zaklęć, np. "2d6+3", "(@item.level)d4", "5+5*floor((@item.level-3)/2)".
    // @item.level to ranga zaklęcia, @actor.level poziom rzucającego.
    public static class DiceFormula
    {
        public static int Roll(string formula, int rank = 1, int level = 1)
        {
            return (int)Math.Floor(new Parser(formula, rank, level, false).Run());
        }

        public static double Average(string formula, int rank = 1, int level = 1)
        {
            return new Parser(formula, rank, level, true).Run();
        }

        private sealed class Parser
        {
            private readonly string _text;
            private readonly int _rank;
            private readonly int _level;
            private readonly bool _average;
            private int _at;

            public Parser(string text, int rank, int level, bool average)
            {
                _text = text.Replace(" ", "");
                _rank = rank;
                _level = level;
                _average = average;
            }

            public double Run()
            {
                double value = Sum();
                if (_at != _text.Length)
                    throw new FormatException($"Nieznany wzór: {_text}");
                return value;
            }

            private bool Take(char symbol)
            {
                if (_at >= _text.Length || _text[_at] != symbol)
                    return false;
                _at++;
                return true;
            }

            private double Sum()
            {
                double value = Product();
                while (true)
                {
                    if (Take('+'))
                        value += Product();
                    else if (Take('-'))
                        value -= Product();
                    else
                        return value;
                }
            }

            private double Product()
            {
                double value = DiceTerm();
                while (true)
                {
                    if (Take('*'))
                        value *= DiceTerm();
                    else if (Take('/'))
                        value /= DiceTerm();
                    else
                        return value;
                }
            }

            private double DiceTerm()
            {
                double count = Primary();
                if (!Take('d'))
                    return count;
                int sides = (int)Primary();
                int dice = Math.Max((int)count, 0);
                return _average ? dice * (sides + 1) / 2.0 : Dice.Roll(sides, dice);
            }

            private double Primary()
            {
                if (Take('-'))
                    return -Primary();
                if (Take('('))
                {
                    double inner = Sum();
                    Take(')');
                    return inner;
                }
                if (Take('@'))
                {
                    string variable = Word();
                    return variable == "item.level" ? _rank : variable == "actor.level" ? _level : throw new FormatException($"Nieznana zmienna: {variable}");
                }

                int start = _at;
                while (_at < _text.Length && (char.IsDigit(_text[_at]) || _text[_at] == '.'))
                    _at++;
                if (_at > start)
                    return double.Parse(_text.AsSpan(start, _at - start), CultureInfo.InvariantCulture);
                return Function(Word());
            }

            private string Word()
            {
                int start = _at;
                while (_at < _text.Length && (char.IsLetter(_text[_at]) || _text[_at] == '.'))
                    _at++;
                return _text.Substring(start, _at - start);
            }

            private double Function(string name)
            {
                if (!Take('('))
                    throw new FormatException($"Nieznany wzór: {_text}");
                List<double> args = new();
                do
                    args.Add(Sum());
                while (Take(','));
                Take(')');
                switch (name)
                {
                    case "floor":
                        return Math.Floor(args[0]);
                    case "ceil":
                        return Math.Ceiling(args[0]);
                    case "min":
                        return Math.Min(args[0], args[1]);
                    case "max":
                        return Math.Max(args[0], args[1]);
                    case "gte":
                        return args[0] >= args[1] ? 1 : 0;
                    case "ternary":
                        return args[0] != 0 ? args[1] : args[2];
                    default:
                        throw new FormatException($"Nieznana funkcja: {name}");
                }
            }
        }
    }
}
