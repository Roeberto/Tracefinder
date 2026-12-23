using Godot;
using Tracefinder.Character;

namespace Tracefinder.UI
{
    public partial class SkillRow : HBoxContainer
    {
        private static readonly Color Trained = UiPalette.Accent;
        private static readonly Color Untrained = UiPalette.Muted;

        public void SetValues(ProficiencyRank rank, string ability, string skillName, int bonus)
        {
            Label rankLabel = GetNode<Label>("Rank");
            rankLabel.Text = UiText.RankLetter(rank);
            rankLabel.AddThemeColorOverride("font_color", rank == ProficiencyRank.Untrained ? Untrained : Trained);
            GetNode<Label>("Ability").Text = ability;
            GetNode<Label>("SkillName").Text = skillName;
            GetNode<Label>("Bonus").Text = UiText.Signed(bonus);
        }
    }
}
