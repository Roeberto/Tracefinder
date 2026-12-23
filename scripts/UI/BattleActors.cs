using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.Combat;

namespace Tracefinder.UI
{
    // Animowane postacie na mapie bitewnej: chód po drodze ruchu, ciosy, strzały, czary, trafienia i upadki
    public partial class BattleGridView
    {
        private const float WalkSpeed = 6.5f;
        private const float FloaterSeconds = 1.1f;
        private const float FlashSeconds = 0.26f;
        private const float IdleRedrawSeconds = 0.12f;

        private sealed class UnitView
        {
            public Vector2 Shown;
            public readonly Queue<GridPos> Path = new();
            public readonly Queue<(CombatDeed Deed, List<UnitView> Waiting)> Deeds = new();
            public (CombatDeed Deed, List<UnitView> Waiting)? Playing;
            public Look Look;
            public Look Armed; // z bronią użytą w pokazywanym ciosie
            public Facing Facing;
            public Motion Motion;
            public float Time;
            public bool Launched;
            // Ile cudzych ciosów i czarów jeszcze do tej jednostki leci; do tego czasu nie widać obrażeń
            public int Incoming;
            public int Hp;
            public bool Down;
            public float Flash;
            public float Offset; // żeby wszyscy nie oddychali równo
        }

        private sealed record Floater(Combatant Unit, string Text, Color Color) { public float Age { get; set; } }
        private sealed record Shot(Vector2 From, Vector2 To, Color Color, bool Arrow, float Seconds, CombatDeed Deed, List<UnitView> Waiting) { public float Age { get; set; } }
        private sealed record Burst(Vector2 At, Color Color, float Radius, bool Rising) { public float Age { get; set; } }

        private readonly Dictionary<Combatant, UnitView> _views = new();
        private readonly List<Floater> _floaters = new();
        private readonly List<Shot> _shots = new();
        private readonly List<Burst> _bursts = new();
        private float _clock;
        private float _sinceDraw;

        private static bool Animated => DisplayServer.GetName() != "headless";

        // Coś się jeszcze rusza, więc następna akcja wroga powinna poczekać
        public bool Busy => Animated && (_shots.Count > 0 || _views.Values.Any(v => v.Path.Count > 0 || v.Playing != null || v.Deeds.Count > 0));

        // Wołane też po przywołaniu istoty w trakcie walki
        public void TrackUnits()
        {
            List<Look> fresh = new();
            foreach (Combatant unit in _encounter.Combatants.Where(c => !_views.ContainsKey(c)))
            {
                UnitView view = new()
                {
                    Shown = new Vector2(unit.Position.X, unit.Position.Y),
                    Look = Looks.Of(unit),
                    Facing = unit.Side == Tracefinder.Combat.Side.Party ? Facing.Right : Facing.Left,
                    Hp = unit.Health.CurrentHp,
                    Down = unit.IsOut,
                    Offset = _views.Count * 0.37f
                };
                _views[unit] = view;
                fresh.Add(view.Look);
                unit.Moved += view.Path.Enqueue;
            }
            if (Animated)
                SpriteArt.Prepare(fresh.Distinct());
        }

        private void OnPerformed(CombatDeed deed)
        {
            TrackUnits();
            if (!Animated || !_views.TryGetValue(deed.Unit, out UnitView view))
                return;
            // Zaklęcie może ruszyć każdego, więc wszyscy czekają na jego skutek
            List<UnitView> waiting = deed.Kind == DeedKind.Spell || deed.Target == null ? _views.Values.ToList() : [_views[deed.Target]];
            foreach (UnitView other in waiting)
                other.Incoming++;
            view.Deeds.Enqueue((deed, waiting));
        }

        private static float SecondsOf(Motion motion) => motion switch
        {
            Motion.Idle => 1.1f,
            Motion.Walk => 0.55f,
            Motion.Attack => 0.46f,
            Motion.Shoot => 0.5f,
            Motion.Cast => 0.62f,
            Motion.Hurt => 0.26f,
            _ => 0.6f
        };

        private static float ImpactOf(Motion motion) => motion == Motion.Attack ? 0.55f : 0.65f;

        public override void _Process(double delta)
        {
            if (_encounter == null)
                return;

            float step = Mathf.Min((float)delta, 0.1f);
            _clock += step;
            bool changed = _floaters.Count > 0 || _shots.Count > 0 || _bursts.Count > 0;
            foreach (Combatant unit in _encounter.Combatants)
            {
                if (_views.TryGetValue(unit, out UnitView view))
                    changed |= Animate(unit, view, step);
            }
            changed |= MoveShots(step);

            foreach (Floater floater in _floaters)
                floater.Age += step;
            _floaters.RemoveAll(f => f.Age >= FloaterSeconds);
            foreach (Burst burst in _bursts)
                burst.Age += step;
            _bursts.RemoveAll(b => b.Age >= 0.5f);

            changed |= MoveCamera(step);
            _sinceDraw += step;
            if (changed || Animated && _sinceDraw >= IdleRedrawSeconds)
            {
                _sinceDraw = 0;
                QueueRedraw();
            }
        }

        // Przybliżona mapa idzie za jednostką, której jest tura
        private bool MoveCamera(float step)
        {
            bool moved = false;
            if (_arrival < 1)
            {
                _arrival = Mathf.Min(1, _arrival + step / 0.9f);
                moved = true;
            }
            Combatant current = _encounter.Current;
            if (_zoom > 1.05f && current != null && !_dragging && (current != _followed || _views[current].Path.Count > 0))
                _wantedCenter = _views[current].Shown + new Vector2(0.5f, 0.5f) * current.Width;
            _followed = current;
            if (_center.DistanceTo(_wantedCenter) > 0.02f)
            {
                _center = _center.Lerp(_wantedCenter, Mathf.Min(1, step * 5));
                moved = true;
            }
            if (moved)
                PlaceGround();
            return moved;
        }

        private static void Set(UnitView view, Motion motion)
        {
            if (view.Motion == motion)
                return;
            view.Motion = motion;
            view.Time = 0;
        }

        private bool Animate(Combatant unit, UnitView view, float step)
        {
            view.Time += step;
            bool active = true;
            if (view.Playing is { } playing)
                Play(unit, view, playing);
            else if (Walk(view, step))
                Set(view, Motion.Walk);
            else if (view.Deeds.Count > 0)
                Begin(unit, view);
            else if (view.Down)
            {
                Set(view, Motion.Death);
                active = view.Time < SecondsOf(Motion.Death);
            }
            else if (view.Motion == Motion.Hurt && view.Time < SecondsOf(Motion.Hurt))
                active = true;
            else
            {
                active = view.Motion != Motion.Idle;
                Set(view, Motion.Idle);
                FaceFoe(unit, view);
            }

            if (view.Flash > 0)
            {
                view.Flash = Mathf.Max(0, view.Flash - step);
                active = true;
            }
            if (view.Incoming <= 0)
                active |= CatchUp(unit, view);
            return active;
        }

        // HP i upadek pokazują się dopiero po trafieniu
        private bool CatchUp(Combatant unit, UnitView view)
        {
            bool changed = false;
            int difference = unit.Health.CurrentHp - view.Hp;
            if (difference != 0)
            {
                view.Hp = unit.Health.CurrentHp;
                _floaters.Add(new Floater(unit, difference > 0 ? $"+{difference}" : difference.ToString(), difference > 0 ? PartyBar : new Color(1f, 0.36f, 0.3f)));
                if (difference < 0)
                {
                    view.Flash = FlashSeconds;
                    if (view.Playing == null && view.Path.Count == 0)
                    {
                        view.Motion = Motion.Hurt;
                        view.Time = 0;
                    }
                }
                changed = true;
            }
            if (view.Down != unit.IsOut)
            {
                view.Down = unit.IsOut;
                changed = true;
            }
            // Forma bojowa, dobyta broń albo opuszczona tarcza zmieniają rysunek
            if (_sinceDraw >= IdleRedrawSeconds && unit is PlayerCombatant)
                view.Look = Looks.Of(unit);
            return changed;
        }

        private static bool Walk(UnitView view, float step)
        {
            if (view.Path.Count == 0)
                return false;

            // Długa droga idzie szybciej, żeby nie czekać
            float distance = step * WalkSpeed * Mathf.Max(1, view.Path.Count / 5f) * (Animated ? 1 : 4);
            while (view.Path.Count > 0 && distance > 0)
            {
                Vector2 next = new(view.Path.Peek().X, view.Path.Peek().Y);
                float gap = view.Shown.DistanceTo(next);
                Turn(view, next - view.Shown);
                view.Shown = view.Shown.MoveToward(next, distance);
                if (gap > distance)
                    break;
                distance -= gap;
                view.Path.Dequeue();
            }
            return true;
        }

        private static void Turn(UnitView view, Vector2 direction)
        {
            if (direction.Length() < 0.01f)
                return;
            view.Facing = Mathf.Abs(direction.Y) > Mathf.Abs(direction.X) * 1.4f
                ? direction.Y > 0 ? Facing.Down : Facing.Up
                : direction.X > 0 ? Facing.Right : Facing.Left;
            // Stwór ma tylko widok z boku
            if (view.Look is Creature && view.Facing is Facing.Up or Facing.Down)
                view.Facing = direction.X >= 0 ? Facing.Right : Facing.Left;
        }

        private void Begin(Combatant unit, UnitView view)
        {
            (CombatDeed deed, List<UnitView> waiting) = view.Deeds.Dequeue();
            view.Playing = (deed, waiting);
            view.Launched = false;
            view.Motion = deed.Kind switch { DeedKind.Strike => Motion.Attack, DeedKind.Shot => Motion.Shoot, _ => Motion.Cast };
            view.Time = 0;
            WeaponLook used = deed.Weapon == null ? WeaponLook.None : Bestiary.WeaponOf(deed.Weapon.ToLowerInvariant());
            view.Armed = view.Look is Figure figure && used is not (WeaponLook.None or WeaponLook.Claws) && used != figure.Weapon
                ? figure with { Weapon = used, Shield = figure.Shield && used is not (WeaponLook.Bow or WeaponLook.Crossbow) } : null;
            if (TargetOf(deed) is Vector2 target)
                Turn(view, target - CenterOf(unit, view));
        }

        private void Play(Combatant unit, UnitView view, (CombatDeed Deed, List<UnitView> Waiting) playing)
        {
            float length = SecondsOf(view.Motion);
            if (!view.Launched && view.Time >= length * ImpactOf(view.Motion))
            {
                view.Launched = true;
                Launch(unit, view, playing.Deed, playing.Waiting);
            }
            if (view.Time < length)
                return;
            view.Playing = null;
            Set(view, Motion.Idle);
        }

        private Vector2 CenterOf(Combatant unit, UnitView view) => view.Shown + new Vector2(0.5f, 0.35f) * unit.Width;

        private Vector2? TargetOf(CombatDeed deed)
        {
            if (deed.Target != null && _views.TryGetValue(deed.Target, out UnitView view))
                return CenterOf(deed.Target, view);
            return new Vector2(deed.At.X + 0.5f, deed.At.Y + 0.5f);
        }

        private void Launch(Combatant unit, UnitView view, CombatDeed deed, List<UnitView> waiting)
        {
            Vector2 from = CenterOf(unit, view);
            Vector2 to = TargetOf(deed) ?? from;
            float distance = from.DistanceTo(to);
            if (deed.Kind == DeedKind.Strike || deed.Target == unit || distance < 0.6f)
                Land(deed, waiting, to);
            else
                _shots.Add(new Shot(from, to, ColorOf(deed), deed.Kind == DeedKind.Shot && deed.DamageType == null, 0.08f + distance / (deed.Kind == DeedKind.Shot ? 26f : 17f), deed, waiting));
        }

        private void Land(CombatDeed deed, List<UnitView> waiting, Vector2 at)
        {
            foreach (UnitView other in waiting)
                other.Incoming--;
            if (deed.Kind == DeedKind.Spell || deed.DamageType != null)
                _bursts.Add(new Burst(at, ColorOf(deed), deed.Target == null ? 2.2f : 0.9f, !deed.Hostile));
        }

        private bool MoveShots(float step)
        {
            foreach (Shot shot in _shots)
                shot.Age += step;
            foreach (Shot shot in _shots.Where(s => s.Age >= s.Seconds).ToList())
            {
                _shots.Remove(shot);
                Land(shot.Deed, shot.Waiting, shot.To);
            }
            return _shots.Count > 0;
        }

        private static Color ColorOf(CombatDeed deed) => deed.DamageType switch
        {
            "fire" => new Color(1f, 0.55f, 0.16f),
            "cold" => new Color(0.62f, 0.88f, 1f),
            "acid" or "poison" => new Color(0.62f, 0.9f, 0.3f),
            "electricity" => new Color(0.72f, 0.72f, 1f),
            "void" or "negative" => new Color(0.6f, 0.3f, 0.8f),
            "mental" => new Color(0.95f, 0.5f, 0.85f),
            "sonic" or "force" => new Color(0.7f, 0.85f, 0.95f),
            "vitality" or "spirit" or "holy" => new Color(1f, 0.93f, 0.6f),
            _ => deed.Hostile ? new Color(0.85f, 0.7f, 1f) : new Color(0.65f, 1f, 0.6f)
        };

        private void FaceFoe(Combatant unit, UnitView view)
        {
            Combatant foe = _encounter.Combatants.Where(c => c.Side != unit.Side && !c.IsOut).OrderBy(c => BattleGrid.DistanceFeet(c, unit)).FirstOrDefault();
            if (foe != null && _views.TryGetValue(foe, out UnitView other))
                Turn(view, CenterOf(foe, other) - CenterOf(unit, view));
        }

        // ---------- rysowanie ----------

        private static Vector2 FeetOf(Combatant unit, UnitView view) => view.Shown + new Vector2(0.5f * unit.Width, unit.Width - 0.16f - 0.06f * unit.Width);

        private SpriteArt.Sprite FrameOf(Combatant unit, UnitView view)
        {
            int count = FigurePainter.Frames(view.Motion);
            // Powalony leży, ale z paskiem życia
            if (view.Motion == Motion.Idle && unit.IsProne)
                return SpriteArt.Frame(view.Look, view.Facing, Motion.Death, FigurePainter.Frames(Motion.Death) - 1);
            float progress = view.Time / SecondsOf(view.Motion);
            int frame = view.Motion switch
            {
                Motion.Idle => Mathf.FloorToInt((progress + view.Offset) * count) % count,
                Motion.Walk => Mathf.FloorToInt(progress * count) % count,
                _ => Mathf.Min(Mathf.FloorToInt(progress * count), count - 1)
            };
            return SpriteArt.Frame(view.Playing != null ? view.Armed ?? view.Look : view.Look, view.Facing, view.Motion, frame);
        }

        private void DrawActors()
        {
            if (_encounter == null)
                return;
            float cell = CellSize;
            Vector2 origin = Origin;
            float pixel = cell / TerrainPainter.Tile;

            List<(float Y, Rect2 Area, SpriteArt.Sprite Sprite, Color Tint)> drawn = new();
            List<(float Y, Rect2 Body)> bodies = new();
            Rect2 Area(SpriteArt.Sprite sprite, Vector2 feet) => new(origin + feet * cell - sprite.Foot * pixel, sprite.Texture.GetSize() * pixel);

            foreach (Combatant unit in _encounter.Combatants)
            {
                // Połkniętego nie widać
                if (unit.SwallowedBy != null || !_views.TryGetValue(unit, out UnitView view))
                    continue;
                Vector2 feet = FeetOf(unit, view);
                SpriteArt.Sprite sprite = FrameOf(unit, view);
                Color tint = view.Down ? new Color(0.72f, 0.68f, 0.72f, unit.Side == Tracefinder.Combat.Side.Party ? 1 : 0.8f) : Colors.White;
                if (view.Flash > 0)
                    tint = tint.Lerp(new Color(2.2f, 0.7f, 0.6f, tint.A), view.Flash / FlashSeconds);
                // Leżący są pod stojącymi na tym samym polu
                drawn.Add((view.Down ? feet.Y - 0.5f : feet.Y, Area(sprite, feet), sprite, tint));
                if (!view.Down)
                    bodies.Add((feet.Y, new Rect2(origin + (feet - new Vector2(0.3f, 1f) * unit.Width) * cell, new Vector2(0.6f, 0.9f) * unit.Width * cell)));
            }
            foreach (Standing prop in _standing)
            {
                Rect2 area = Area(prop.Sprite, prop.Feet);
                // Korona drzewa nie chowa postaci stojącej za nią
                bool covers = prop.Kind != "lamp" && bodies.Any(b => b.Y < prop.Feet.Y && b.Body.Intersects(area.Grow(-pixel * 5)));
                drawn.Add((prop.Feet.Y, area, prop.Sprite, covers ? new Color(1, 1, 1, 0.45f) : Colors.White));
            }
            foreach ((_, Rect2 area, SpriteArt.Sprite sprite, Color tint) in drawn.OrderBy(d => d.Y))
                _actors.DrawTextureRect(sprite.Texture, area, false, tint);
        }

        private void DrawOverlay()
        {
            if (_encounter == null)
                return;
            float cell = CellSize;
            Vector2 origin = Origin;
            foreach (Combatant unit in _encounter.Combatants)
            {
                if (unit.SwallowedBy == null && _views.TryGetValue(unit, out UnitView view) && !view.Down)
                    DrawBar(unit, view, cell, origin);
            }
            foreach (Shot shot in _shots)
                DrawShot(shot, cell, origin);
            foreach (Burst burst in _bursts)
                DrawBurst(burst, cell, origin);
            DrawFloaters(cell, origin);
            if (_hover.HasValue)
                DrawHover(cell, origin);
        }

        private void DrawBar(Combatant unit, UnitView view, float cell, Vector2 origin)
        {
            float width = cell * Mathf.Min(unit.Width, 2) * 0.72f;
            float height = Mathf.Max(Mathf.Round(cell * 0.09f), 4);
            Vector2 feet = origin + FeetOf(unit, view) * cell;
            Rect2 bar = new((feet + new Vector2(-width / 2, cell * 0.12f)).Round(), new Vector2(Mathf.Round(width), height));
            float fraction = Mathf.Clamp((float)view.Hp / Mathf.Max(unit.Health.MaxHp, 1), 0, 1);
            _overlay.DrawRect(bar.Grow(2), new Color(0.06f, 0.05f, 0.09f, 0.9f));
            Color color = unit.Side == Tracefinder.Combat.Side.Party ? PartyBar : EnemyBar;
            Rect2 filled = new(bar.Position, new Vector2(bar.Size.X * fraction, bar.Size.Y));
            _overlay.DrawRect(filled, color);
            _overlay.DrawRect(new Rect2(filled.Position, new Vector2(filled.Size.X, Mathf.Ceil(height / 3))), color.Lightened(0.3f));
        }

        private void DrawShot(Shot shot, float cell, Vector2 origin)
        {
            float progress = Mathf.Clamp(shot.Age / shot.Seconds, 0, 1);
            Vector2 at = origin + shot.From.Lerp(shot.To, progress) * cell - new Vector2(0, Mathf.Sin(progress * Mathf.Pi) * cell * 0.3f);
            Vector2 direction = (shot.To - shot.From).Normalized();
            float pixel = cell / TerrainPainter.Tile;
            if (shot.Arrow)
            {
                _overlay.DrawLine(at - direction * cell * 0.5f, at, new Color(0.36f, 0.22f, 0.12f), pixel * 1.6f);
                _overlay.DrawLine(at, at + direction * cell * 0.12f, new Color(0.86f, 0.9f, 0.95f), pixel * 2.4f);
                return;
            }
            for (int i = 5; i >= 0; i--)
            {
                float size = pixel * (6 - i * 0.8f);
                Vector2 place = at - direction * i * pixel * 4;
                _overlay.DrawRect(new Rect2(place - new Vector2(size, size) / 2, new Vector2(size, size)), new Color(i == 0 ? shot.Color.Lightened(0.6f) : shot.Color, 1 - i * 0.16f));
            }
        }

        // Rozprysk z kwadratowych iskier; pomocne czary unoszą się w górę
        private void DrawBurst(Burst burst, float cell, Vector2 origin)
        {
            float progress = burst.Age / 0.5f;
            float pixel = cell / TerrainPainter.Tile;
            int count = burst.Radius > 1.5f ? 34 : 14;
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.4f;
                float reach = burst.Radius * (0.35f + 0.65f * (i * 37 % 100) / 100f) * Mathf.Sqrt(progress);
                Vector2 offset = burst.Rising
                    ? new Vector2(Mathf.Cos(angle) * 0.45f * burst.Radius, 0.4f - progress * 1.1f * (0.5f + i % 5 * 0.14f))
                    : new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.7f) * reach;
                float size = pixel * (4.5f - 3 * progress);
                _overlay.DrawRect(new Rect2(origin + (burst.At + offset) * cell - new Vector2(size, size) / 2, new Vector2(size, size)), new Color(i % 3 == 0 ? burst.Color.Lightened(0.5f) : burst.Color, 1 - progress));
            }
        }

        private void DrawFloaters(float cell, Vector2 origin)
        {
            Font font = GetThemeDefaultFont();
            int fontSize = Mathf.Max((int)(cell * 0.5f), 16);
            // Kilka liczb nad tą samą jednostką układa się jedna nad drugą
            Dictionary<Combatant, int> stacked = new();
            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                Floater floater = _floaters[i];
                int row = stacked.GetValueOrDefault(floater.Unit);
                stacked[floater.Unit] = row + 1;
                float progress = floater.Age / FloaterSeconds;
                float alpha = Mathf.Clamp((1 - progress) * 2.5f, 0, 1);
                float width = font.GetStringSize(floater.Text, HorizontalAlignment.Left, -1, fontSize).X;
                Vector2 place = origin + (_views[floater.Unit].Shown + new Vector2(0.5f * floater.Unit.Width, -0.25f - 0.7f * progress - 0.5f * row)) * cell - new Vector2(width / 2, 0);
                _overlay.DrawStringOutline(font, place, floater.Text, HorizontalAlignment.Left, -1, fontSize, 8, new Color(0.06f, 0.05f, 0.09f, alpha));
                _overlay.DrawString(font, place, floater.Text, HorizontalAlignment.Left, -1, fontSize, new Color(floater.Color, alpha));
            }
        }
    }
}
