using System;
using System.Globalization;
using System.Text.Json;

namespace Tracefinder.Character
{
    // Wzory z danych Foundry, np. "ternary(gte(@actor.level,17),3,2)"
    public class OptionFormula
    {
        private readonly string _text;
        private readonly Func<string, double> _variable;
        private int _pos;

        private OptionFormula(string text, Func<string, double> variable)
        {
            _text = text;
            _variable = variable;
        }

        public static int Evaluate(string text, Func<string, double> variable)
        {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int plain))
                return plain;
            OptionFormula formula = new(text, variable);
            double value = formula.Sum();
            formula.Skip();
            if (formula._pos != text.Length)
                throw new FormatException($"Niezrozumiały wzór: {text}");
            return (int)Math.Floor(value);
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
            double value = Unit();
            while (true)
            {
                if (Take('*'))
                    value *= Unit();
                else if (Take('/'))
                    value /= Unit();
                else
                    return value;
            }
        }

        private double Unit()
        {
            if (Take('-'))
                return -Unit();
            if (Take('('))
            {
                double inner = Sum();
                Expect(')');
                return inner;
            }

            int start = _pos;
            while (_pos < _text.Length && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] is '.' or '@' or '_'))
                _pos++;
            string word = _text.Substring(start, _pos - start);
            if (word.Length == 0)
                throw new FormatException($"Niezrozumiały wzór: {_text}");
            if (char.IsDigit(word[0]))
                return double.Parse(word, CultureInfo.InvariantCulture);
            if (word[0] == '@')
                return _variable(word);
            return Function(word);
        }

        private double Function(string name)
        {
            Expect('(');
            double a = Sum();
            double b = Take(',') ? Sum() : 0;
            double c = Take(',') ? Sum() : 0;
            Expect(')');
            return name switch
            {
                "floor" => Math.Floor(a),
                "ceil" => Math.Ceiling(a),
                "max" => Math.Max(a, b),
                "min" => Math.Min(a, b),
                "clamp" => Math.Clamp(b, a, c),
                "ternary" => a != 0 ? b : c,
                "gte" => a >= b ? 1 : 0,
                "gt" => a > b ? 1 : 0,
                "lte" => a <= b ? 1 : 0,
                "lt" => a < b ? 1 : 0,
                "eq" => a == b ? 1 : 0,
                _ => throw new FormatException($"Nieznana funkcja {name} we wzorze: {_text}")
            };
        }

        private void Skip()
        {
            while (_pos < _text.Length && _text[_pos] == ' ')
                _pos++;
        }

        private bool Take(char c)
        {
            Skip();
            if (_pos >= _text.Length || _text[_pos] != c)
                return false;
            _pos++;
            Skip();
            return true;
        }

        private void Expect(char c)
        {
            if (!Take(c))
                throw new FormatException($"Oczekiwano '{c}' we wzorze: {_text}");
        }
    }

    // Warunki z danych Foundry: lista to koniunkcja, obiekt to operator, tekst to cecha postaci
    public static class OptionPredicate
    {
        public static bool Test(JsonElement? predicate, Func<string, bool> atom, Func<string, double> number)
        {
            return predicate == null || Test(predicate.Value, atom, number);
        }

        private static bool Test(JsonElement predicate, Func<string, bool> atom, Func<string, double> number)
        {
            switch (predicate.ValueKind)
            {
                case JsonValueKind.String:
                    return atom(predicate.GetString());
                case JsonValueKind.Array:
                    return All(predicate, atom, number);
                case JsonValueKind.Object:
                    foreach (JsonProperty property in predicate.EnumerateObject())
                    {
                        if (!Operator(property.Name, property.Value, atom, number))
                            return false;
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static bool Operator(string name, JsonElement value, Func<string, bool> atom, Func<string, double> number)
        {
            switch (name)
            {
                case "and":
                    return All(value, atom, number);
                case "or":
                    return Any(value, atom, number);
                case "nor":
                    return !Any(value, atom, number);
                case "nand":
                    return !All(value, atom, number);
                case "not":
                    return !Test(value, atom, number);
            }

            double left = Number(value[0], number);
            double right = Number(value[1], number);
            return name switch
            {
                "gte" => left >= right,
                "gt" => left > right,
                "lte" => left <= right,
                "lt" => left < right,
                "eq" => left == right,
                _ => false
            };
        }

        private static double Number(JsonElement value, Func<string, double> number)
        {
            return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : number(value.GetString());
        }

        private static bool All(JsonElement list, Func<string, bool> atom, Func<string, double> number)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (!Test(item, atom, number))
                    return false;
            }
            return true;
        }

        private static bool Any(JsonElement list, Func<string, bool> atom, Func<string, double> number)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (Test(item, atom, number))
                    return true;
            }
            return false;
        }
    }
}
