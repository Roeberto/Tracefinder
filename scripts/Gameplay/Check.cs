using System;

namespace Tracefinder.Gameplay
{
	public static class Check
	{
		public static DegreeOfSuccess Determine(int total, int dc)
		{
			if (total >= dc + 10)
				return DegreeOfSuccess.CriticalSuccess;
			if (total >= dc)
				return DegreeOfSuccess.Success;
			if (total <= dc - 10)
				return DegreeOfSuccess.CriticalFailure;
			return DegreeOfSuccess.Failure;
		}


		public static DegreeOfSuccess Shift(DegreeOfSuccess degree, int steps)
		{
			return (DegreeOfSuccess)(Math.Clamp(((int)degree + steps),0,3));
		}
		
		public record Result(int Natural, int Total, int Dc, DegreeOfSuccess Degree);
		
		public static Result Roll(int bonus, int dc)
		{
			int natural = Dice.Roll(Dice.DiceSize.D20, 1);
			return Evaluate(natural, natural + bonus, dc);
		}

		// GM Core s. 52: DC według poziomu 0-20
		public static int LevelDc(int level)
		{
			int[] dcs = [14, 15, 16, 18, 19, 20, 22, 23, 24, 26, 27, 28, 30, 31, 32, 34, 35, 36, 38, 39, 40];
			return dcs[Math.Clamp(level, 0, dcs.Length - 1)];
		}

		public static Result Evaluate(int natural, int total, int dc)
		{
			DegreeOfSuccess degree = Determine(total,dc);
			if (natural == 20)
				degree = Shift(degree, +1);
			else if (natural == 1)
				degree = Shift(degree, -1);
			return new Result(natural,total,dc,degree);
		}

	}
}
