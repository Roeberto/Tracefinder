using System.Threading.Tasks;
using Godot;
using Tracefinder.Art;
using Tracefinder.Character;
using Tracefinder.UI;
using Tracefinder.World;

namespace Tracefinder
{

public partial class MainMenu : Control
{
	private Task<PixelCanvas> _painting;
	private TextureRect _world;
	private double _time;

	// Losowy świat maluje się w tle, żeby menu otwierało się od razu
	private void PaintBackdrop()
	{
		if (WorldArt.Headless)
			return;
		int seed = GD.RandRange(1, 999999);
		_painting = Task.Run(() =>
		{
			Campaign world = Campaign.New(seed, new CharacterCore { Name = "", ClassID = "Fighter" });
			return WorldPainter.Paint(world.Map, world.Geography);
		});
	}

	public override void _Process(double delta)
	{
		if (_painting is { IsCompletedSuccessfully: true })
		{
			_world = new TextureRect { Texture = SpriteArt.ToTexture(_painting.Result), Material = WorldArt.Sharp, Scale = Vector2.One * 3, Modulate = new Color(0.62f, 0.64f, 0.8f, 0), MouseFilter = MouseFilterEnum.Ignore };
			_painting = null;
			GetNode("Background").AddSibling(_world);
			CreateTween().TweenProperty(_world, "modulate:a", 1f, 0.8);
		}
		if (_world == null)
			return;
		_time += delta;
		Vector2 room = _world.Texture.GetSize() * 3 - Size;
		_world.Position = -room * new Vector2(0.5f + 0.5f * Mathf.Sin((float)_time * 0.03f), 0.5f + 0.5f * Mathf.Sin((float)_time * 0.021f + 1));
	}

	public override void _Ready()
	{
		PaintBackdrop();
		// Niezapisany stan z poprzedniej sceny znika, a Kontynuuj zawsze czyta plik
		GameSession.Campaign = null;
		GameSession.Character = null;
		GameSession.PendingHero = null;
		GameSession.PendingPlan = null;

		Button continueButton = GetNode<Button>("%ContinueButton");
		continueButton.Disabled = !CampaignStorage.HasSave;
		continueButton.Pressed += OnContinue;
		GetNode<Button>("%NewGameButton").Pressed += OnNewGame;
		Button quit = GetNode<Button>("%QuitButton");
		CheckBox sound = new() { Name = "SoundCheck", Text = "Dźwięki walki", ButtonPressed = Sound.Enabled, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
		sound.Toggled += enabled => Sound.Enabled = enabled;
		quit.AddSibling(sound);
		quit.Pressed += () => GetTree().Quit();
	}

	private void OnContinue()
	{
		if (!CampaignStorage.Load())
		{
			GetNode<Label>("%MenuMessage").Text = "Nie udało się odczytać zapisu gry.";
			return;
		}
		GetTree().ChangeSceneToFile("res://scenes/Exploration.tscn");
	}

	private void OnNewGame()
	{
		if (!CampaignStorage.HasSave)
		{
			GetTree().ChangeSceneToFile("res://scenes/CharacterCreator.tscn");
			return;
		}

		ConfirmationDialog dialog = new()
		{
			Name = "NewGameDialog",
			Title = "Nowa gra",
			DialogText = "Nowa przygoda po rozpoczęciu zastąpi obecny zapis gry. Kontynuować?",
			OkButtonText = "Tak",
			CancelButtonText = "Nie"
		};
		dialog.Confirmed += () => GetTree().ChangeSceneToFile("res://scenes/CharacterCreator.tscn");
		AddChild(dialog);
		dialog.PopupCentered();
	}
}

}
