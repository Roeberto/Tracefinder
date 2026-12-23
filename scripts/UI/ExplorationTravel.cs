using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Kamera od całego świata po okolicę oraz marsz po wyznaczonej trasie
    public partial class ExplorationView
    {
        private const float PlaceZoom = 3f;
        private const float MaxZoom = 4f;
        private const float RegionZoom = 1.35f;
        private const float WheelStep = 1.18f;
        private const float RouteHaste = 2f;
        private const float FightZoom = 6f;

        private readonly Queue<Vector2> _route = new();
        private Camera2D _camera;
        private Vector2 _focus;
        private float _zoom = PlaceZoom;
        private float _wantedZoom = PlaceZoom;
        // Kamera puszczona wolno zostaje na miejscu, aż bohater znowu ruszy
        private bool _free;
        private bool _wasFree;
        private Vector2? _dragged;

        private Vector2 WorldSize => new Vector2(_campaign.Map.Width, _campaign.Map.Height) * CellSize;
        private Vector2 ViewSize => GetViewport().GetVisibleRect().Size;
        private float WorldZoom => Math.Min(ViewSize.X / WorldSize.X, ViewSize.Y / WorldSize.Y);
        private Vector2 PointUnder(Vector2 screen) => _camera.Position + (screen - ViewSize / 2) / _zoom;

        private void SetUpCamera()
        {
            _camera = _player.GetNode<Camera2D>("Camera2D");
            _camera.TopLevel = true;
            _camera.PositionSmoothingEnabled = false;
            RenderingServer.SetDefaultClearColor(new Color(0.059f, 0.137f, 0.314f));
            _focus = _player.Position;
            if (!WorldArt.Headless)
                _zoom = RegionZoom;
            PlaceCamera();

            _message.Text = "WASD, strzałki albo kliknięcie: marsz. Kółko myszy i M: mapa świata.";
            Button map = new() { Name = "MapButton", Text = "Mapa świata", FocusMode = Control.FocusModeEnum.None, TooltipText = "Oddal do całego świata albo wróć do bohatera (M). Kółko myszy przybliża, środkowy przycisk przesuwa." };
            map.Pressed += ToggleWorld;
            GetNode<HBoxContainer>("Hud/Root/Hotbar/Row").AddChild(map);
        }

        public void ToggleWorld()
        {
            bool far = _wantedZoom < ExplorationMap.FarZoom;
            _free = !far;
            _wantedZoom = far ? PlaceZoom : WorldZoom;
            if (!far)
                _focus = WorldSize / 2;
        }

        private void ShowRegion(Region region)
        {
            Vector2 size = new Vector2(region.Right - region.Left + 1, region.Bottom - region.Top + 1) * CellSize;
            _focus = (new Vector2(region.Left, region.Top) * CellSize) + size / 2;
            _wantedZoom = Math.Clamp(Math.Min(ViewSize.X / size.X, ViewSize.Y / size.Y), RegionZoom, PlaceZoom);
            _free = true;
        }

        private void PlaceCamera()
        {
            // Zapas u góry i u dołu, żeby paski nie zasłaniały skraju świata
            Vector2 half = ViewSize / 2 / _zoom;
            Vector2 at = _free ? _focus : _player.Position;
            float slackTop = Math.Min(CellSize * 2, 144 / _zoom);
            float slackBottom = Math.Min(CellSize * 3, 200 / _zoom);
            at.X = half.X * 2 >= WorldSize.X ? WorldSize.X / 2 : Math.Clamp(at.X, half.X, WorldSize.X - half.X);
            at.Y = half.Y * 2 >= WorldSize.Y ? WorldSize.Y / 2 : Math.Clamp(at.Y, half.Y - slackTop, WorldSize.Y - half.Y + slackBottom);
            _camera.Position = at;
            _camera.Zoom = Vector2.One * _zoom;
            _map.ViewZoom = _zoom;
        }

        public override void _Process(double delta)
        {
            if (_campaign == null || _camera == null)
                return;
            _zoom = Mathf.Abs(_wantedZoom - _zoom) < 0.002f ? _wantedZoom : Mathf.Lerp(_zoom, _wantedZoom, 1 - Mathf.Exp((float)delta * -7));
            PlaceCamera();
            // Panel miejsca należy do okolicy bohatera, więc przy oglądaniu świata nie zasłania mapy
            if (_free)
                GetNode<Control>("%SitePanel").Visible = false;
            else if (_wasFree && !_leaving)
                Refresh();
            _wasFree = _free;
        }

        public override void _UnhandledInput(InputEvent @event)
        {
            if (_campaign == null || _camera == null || _leaving)
                return;
            switch (@event)
            {
                case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.M }:
                    ToggleWorld();
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } wheel:
                    Wheel(wheel.Position, WheelStep);
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } wheel:
                    Wheel(wheel.Position, 1 / WheelStep);
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Middle or MouseButton.Right } drag:
                    _dragged = drag.Pressed ? drag.Position : null;
                    break;
                case InputEventMouseMotion motion:
                    if (_dragged is Vector2 from)
                    {
                        _focus = _camera.Position - (motion.Position - from) / _zoom;
                        _free = true;
                        _dragged = motion.Position;
                    }
                    Vector2 under = PointUnder(motion.Position) / CellSize;
                    _map.Hovered = _campaign.Geography.RegionAt(Mathf.FloorToInt(under.X), Mathf.FloorToInt(under.Y));
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click:
                    OnMapClick(PointUnder(click.Position));
                    break;
            }
        }

        private void Wheel(Vector2 cursor, float step)
        {
            Vector2 point = PointUnder(cursor);
            _wantedZoom = Math.Clamp(_wantedZoom * step, WorldZoom, MaxZoom);
            // Blisko bohatera kamera zostaje przy nim, a z daleka przybliża to, co pod kursorem
            if (!_free && _wantedZoom >= ExplorationMap.FarZoom && _zoom >= ExplorationMap.FarZoom)
                return;
            _focus = step > 1 ? point + (_camera.Position - point) / step : _camera.Position;
            _free = true;
        }

        // Kolejne przybliżenia: świat, kraina, okolica. Miejsce albo pole okolicy wyznacza trasę marszu.
        private void OnMapClick(Vector2 point)
        {
            int x = Mathf.FloorToInt(point.X / CellSize);
            int y = Mathf.FloorToInt(point.Y / CellSize);
            if (_map.SiteUnder(point) is Site site)
                WalkTo(site.X, site.Y);
            else if (_zoom >= ExplorationMap.FarZoom)
                WalkTo(x, y);
            else if (_campaign.Geography.RegionAt(x, y) is Region region)
                ShowRegion(region);
        }

        // Zwraca liczbę pól do przejścia; -1, gdy nie ma drogi lądem
        public int WalkTo(int x, int y)
        {
            _route.Clear();
            List<(int X, int Y)> path = _campaign.CanWalk(x, y) ? _campaign.Geography.PathBetween((_campaign.X, _campaign.Y), (x, y)) : null;
            foreach ((int px, int py) in path?.Skip(1) ?? [])
                _route.Enqueue(CenterOf(px, py));
            _map.Route = _route.ToArray();
            if (path == null)
                _message.Text = "Nie ma tam drogi lądem.";
            else if (path.Count > 1)
            {
                Region region = _campaign.Geography.RegionAt(x, y);
                string target = _campaign.SiteAt(x, y)?.Name ?? WorldMapCanvas.NameFor(_campaign.Map[x, y]);
                _message.Text = $"Marsz: {target}, {region?.Name}. Pól do przejścia: {path.Count - 1}.";
                _free = false;
            }
            return path?.Count - 1 ?? -1;
        }

        private void StopRoute()
        {
            _route.Clear();
            _map.Route = [];
        }

        private void FollowRoute(float delta)
        {
            if (Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down") != Vector2.Zero)
            {
                _free = false;
                StopRoute();
                return;
            }
            if (_route.Count == 0)
                return;
            _player.Position = _player.Position.MoveToward(_route.Peek(), (float)_player.Get("Speed") * RouteHaste * delta);
            if (_player.Position.DistanceTo(_route.Peek()) < 0.5f)
            {
                _route.Dequeue();
                _map.Route = _route.ToArray();
            }
        }

        // Najpierw zbliżenie na miejsce starcia, potem ekran walki, który sam się przybliża dalej
        private void DiveIntoFight()
        {
            _leaving = true;
            _free = false;
            _wantedZoom = FightZoom;
            GetTree().CreateTimer(0.45).Timeout += () => Leave("res://scenes/Encounter.tscn");
        }

        private void RefreshFigures()
        {
            _map.SetParty(_campaign.Party.Where(m => m == _campaign.Hero || !m.Health.IsDead).Select(m => (Look)Looks.Of(m)), _player.Position);
        }
    }
}
