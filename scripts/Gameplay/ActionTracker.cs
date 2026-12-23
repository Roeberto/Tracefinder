using System;

namespace Tracefinder.Gameplay
{
    public class ActionTracker
    {
        public const int MaxMainAction = 3;
        public const int MaxReaction = 1;

        public int MainActions { get; private set; } = MaxMainAction;
        public int Reaction { get; private set; } = MaxReaction;
        public int AttacksThisTurn { get; private set; }
        // Akcje z ograniczeniem: Haste daje Strike albo Stride, a niektóre zaklęcia skupienia sam ruch albo sam atak
        public int HasteActions { get; private set; }
        public int FreeMoves { get; private set; }
        public int FreeStrikes { get; private set; }
        public int FreeSteps { get; private set; }
        public int PressActions { get; private set; } // Desperate Finisher
        public int FlairActions { get; private set; } // Panache Paragon: tylko akcja z cechą bravado

        public bool CanUseMainAction(int actionCost)
        {
            return MainActions >= actionCost;
        }

        public bool CanMove => MainActions > 0 || HasteActions > 0 || FreeMoves > 0;
        public bool CanStrike => MainActions > 0 || HasteActions > 0 || FreeStrikes > 0;
        public bool CanStep => MainActions > 0 || FreeMoves > 0 || FreeSteps > 0;
        public bool CanDoAnything => MainActions > 0 || HasteActions > 0 || FreeMoves > 0 || FreeStrikes > 0 || PressActions > 0 || FlairActions > 0;

        public void UseMove()
        {
            if (FreeMoves > 0)
                FreeMoves--;
            else if (HasteActions > 0)
                HasteActions--;
            else
                UseMainAction(1);
        }

        public void UseStrike()
        {
            if (FreeStrikes > 0)
                FreeStrikes--;
            else if (HasteActions > 0)
                HasteActions--;
            else
                UseMainAction(1);
        }

        public void UseStep()
        {
            if (FreeSteps > 0)
                FreeSteps--;
            else if (FreeMoves > 0)
                FreeMoves--;
            else
                UseMainAction(1);
        }

        public void GrantFreeStep() => FreeSteps++;
        public void GrantFreeMoves(int count) => FreeMoves += count;
        public void GrantFreeStrike() => FreeStrikes++;
        public void GrantHaste() => HasteActions = 1;
        public void GrantPress() => PressActions = 1;
        public void UsePress() => PressActions = 0;
        public void GrantFlair() => FlairActions = 1;
        public void UseFlair() => FlairActions = 0;
        public void GrantReaction() => Reaction++;
        public void LoseReactions() => Reaction = 0;

        // Akcja, po której tura się kończy
        public void EndActions()
        {
            MainActions = HasteActions = FreeMoves = FreeStrikes = FreeSteps = PressActions = FlairActions = 0;
        }

        public void RegisterAttack()
        {
            AttacksThisTurn++;
        }

        // Exacting Strike: chybiony atak nie zwiększa kary
        public void ForgetAttack()
        {
            AttacksThisTurn = Math.Max(AttacksThisTurn - 1, 0);
        }

        public void UseMainAction(int actionCost)
        {
            MainActions = Math.Max(MainActions - actionCost, 0);
        }

        public void RestoreMainAction(int actionCost)
        {
            MainActions = Math.Min(MainActions + actionCost, MaxMainAction);
        }

        public void UseReaction()
        {
            Reaction = Math.Max(Reaction - 1, 0);
        }

        public void RestoreReaction()
        {
            // Dodatkowa reakcja, np. z Preparation, zostaje
            Reaction = Math.Max(Reaction, MaxReaction);
        }

        public void ResetTurn()
        {
            MainActions = MaxMainAction;
            Reaction = MaxReaction;
            AttacksThisTurn = 0;
            HasteActions = 0;
            FreeMoves = 0;
            FreeStrikes = 0;
            FreeSteps = 0;
            PressActions = 0;
            FlairActions = 0;
        }
    }
}
