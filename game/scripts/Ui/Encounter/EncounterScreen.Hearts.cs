using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const float PreferenceHeartSpacing = 250f;
    private const float PreferenceHeartAngleSpread = 45;
    private const float MinimumPreferenceHeartSpeed = 30;
    private const float MaximumPreferenceHeartSpeed = 45;
    private const float PreferenceHeartSize = 10;
    private const float PreferenceHeartScaleRate = 3.5f;
    private const float PreferenceHeartDamping = 0.1f;
    private const float PreferenceHeartLifetime = 1;
    private sealed class PreferenceHeart(TextureRect image, Vector2 velocity)
    {
        internal readonly TextureRect Image = image;
        internal Vector2 Velocity = velocity;
        internal float Age;
    }

    private readonly List<PreferenceHeart> _preferenceHearts = [];
    private Control? _preferenceHeartLayer;
    private Texture2D? _playerHeart;
    private Texture2D? _partnerHeart;
    private bool[] _preferenceHeartCycle = [];
    private int _preferenceHeartIndex;
    private float _preferenceHeartDistance;

    private void InitializePreferenceHearts()
    {
        if (_preferenceHeartLayer is not null)
        {
            return;
        }
        // 47BB50 loads the original UI sprites; 47FC70 emits them along the cursor path.
        _playerHeart = Assets.Instance.Texture("Heart_Blue.bmp");
        _partnerHeart = Assets.Instance.Texture("Heart_Red.bmp");
        _preferenceHeartLayer = new Control
        {
            Name = "PreferenceHearts",
            MouseFilter = MouseFilterEnum.Ignore,
            Material = new CanvasItemMaterial
            {
                BlendMode = CanvasItemMaterial.BlendModeEnum.Add
            },
        };
        AddChild(_preferenceHeartLayer);
        _preferenceHeartLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshPreferenceHearts();
    }

    private void RefreshPreferenceHearts()
    {
        _preferenceHeartIndex = 0;
        if (_style is not { } style)
        {
            _preferenceHeartCycle = [];

            return;
        }
        var matches = Session.CurrentPreferenceMatches(style, OutsideFinishEffectActive ? EncounterClimaxMode.Outside : null);
        bool initiatorFirst = Session.PlaybackRoles.InitiatorPrimary;
        int firstMatches = initiatorFirst ? matches.Initiator : matches.Recipient;
        int secondMatches = initiatorFirst ? matches.Recipient : matches.Initiator;
        bool firstIsPlayer = (initiatorFirst ? _request.InitiatorSeat : _request.RecipientSeat) == _playerSeat;
        bool secondIsPlayer = (initiatorFirst ? _request.RecipientSeat : _request.InitiatorSeat) == _playerSeat;
        var cycle = new List<bool>(firstMatches + secondMatches);
        // 47FC70 alternates match tickets starting at the second participant in the current animation.
        int maximumMatches = Math.Max(firstMatches, secondMatches);
        for (int matchIndex = 0; matchIndex < maximumMatches; matchIndex++)
        {
            if (matchIndex < secondMatches)
                cycle.Add(secondIsPlayer);

            if (matchIndex < firstMatches)
                cycle.Add(firstIsPlayer);
        }
        _preferenceHeartCycle = cycle.ToArray();
    }

    private void EmitPreferenceHearts(InputEventMouseMotion motion)
    {
        if (Session.Ending || _preferenceHeartLayer is null || _preferenceHeartCycle.Length == 0)
        {
            return;
        }
        // The scene receives raw viewport input before GUI controls consume it.
        // Convert both endpoints so high-resolution canvas stretching does not
        // move the feedback away from the pointer or change its logical density.
        var inverse = GetGlobalTransformWithCanvas().AffineInverse();
        var pathStart = inverse * (motion.Position - motion.Relative);
        var pathEnd = inverse * motion.Position;
        var delta = pathEnd - pathStart;
        float pathLength = delta.Length();
        if (pathLength <= 0)
        {
            return;
        }

        var direction = delta / pathLength;
        float spacing = PreferenceHeartSpacing / _preferenceHeartCycle.Length;
        float distance = _preferenceHeartDistance;
        var window = GetWindow();
        float resolutionScale = (float)window.Size.X / FrameSize.X;
        float stretchScale = window.GetStretchTransform().Scale.X;
        // 48B2E0 and 613910 each apply the native width/1280 scale.
        float heartSizePixels = PreferenceHeartSize * resolutionScale * resolutionScale / stretchScale;
        var heartSize = Vector2.One * heartSizePixels;
        var center = heartSize / 2;
        while (distance < pathLength)
        {
            bool player = _preferenceHeartCycle[_preferenceHeartIndex];
            var texture = player ? _playerHeart : _partnerHeart;
            if (texture is not null)
            {
                float spreadFactor = _preferenceHeartCycle.Length + 1;
                float minimumAngle = -PreferenceHeartAngleSpread * spreadFactor;
                float maximumAngle = PreferenceHeartAngleSpread * spreadFactor;
                float angleDraw = Random.Shared.NextSingle();
                float spread = Mathf.Lerp(minimumAngle, maximumAngle, angleDraw);
                float angle = direction.Angle() + Mathf.Pi + Mathf.DegToRad(spread);
                float minimumSpeed = MinimumPreferenceHeartSpeed * spreadFactor;
                float maximumSpeed = MaximumPreferenceHeartSpeed * spreadFactor;
                float speedDraw = Random.Shared.NextSingle();
                float speed = Mathf.Lerp(minimumSpeed, maximumSpeed, speedDraw);
                var image = new TextureRect
                {
                    Name = player ? "PlayerHeart" : "PartnerHeart",
                    Texture = texture,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Position = pathStart + direction * distance - center,
                    Size = heartSize,
                    PivotOffset = center,
                    MouseFilter = MouseFilterEnum.Ignore,
                    UseParentMaterial = true,
                };
                _preferenceHeartLayer.AddChild(image);
                var velocity = Vector2.FromAngle(angle) * speed;
                var heart = new PreferenceHeart(image, velocity);
                _preferenceHearts.Add(heart);
            }
            _preferenceHeartIndex = (_preferenceHeartIndex + 1) % _preferenceHeartCycle.Length;
            distance += spacing;
        }
        _preferenceHeartDistance = distance - pathLength;
    }

    private void TickPreferenceHearts(double delta)
    {
        float seconds = (float)Math.Max(0, delta);
        for (int heartIndex = _preferenceHearts.Count - 1; heartIndex >= 0; heartIndex--)
        {
            var heart = _preferenceHearts[heartIndex];
            // 48B420 uses the prior age for movement/appearance, then advances
            // age and damps velocity. These UI effects continue while playback is paused.
            heart.Image.Position += heart.Velocity * seconds;
            heart.Image.Scale = Vector2.One * (1 + PreferenceHeartScaleRate * heart.Age);
            float alpha = 1 - heart.Age;
            heart.Image.Modulate = new Color(
                1,
                1,
                1,
                alpha);
            heart.Age += seconds;
            float damping = 1 - heart.Age * PreferenceHeartDamping;
            heart.Velocity *= Math.Max(0, damping);
            if (heart.Age > PreferenceHeartLifetime)
            {
                heart.Image.QueueFree();
                _preferenceHearts.RemoveAt(heartIndex);
            }
        }
    }
}
