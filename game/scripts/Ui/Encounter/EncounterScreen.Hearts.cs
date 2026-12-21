using AAReborn.AssetLoading;
using AAReborn.Gameplay.Encounters;
using Godot;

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

    private readonly List<PreferenceHeart> _preferenceHearts = [];
    private Texture2D? _partnerHeart;
    private Texture2D? _playerHeart;
    private bool[] _preferenceHeartCycle = [];
    private float _preferenceHeartDistance;
    private int _preferenceHeartIndex;
    private Control? _preferenceHeartLayer;

    private void InitializePreferenceHearts()
    {
        if (_preferenceHeartLayer is not null)
            return;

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
            }
        };

        AddChild(_preferenceHeartLayer);
        _preferenceHeartLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshPreferenceHearts();
    }

    private void RefreshPreferenceHearts()
    {
        _preferenceHeartIndex = 0;

        if (_style is null)
        {
            _preferenceHeartCycle = [];

            return;
        }

        CampusEncounterSession.PreferenceMatches matches = Session.CurrentPreferenceMatches;
        bool initiatorFirst = Session.PlaybackRoles.InitiatorPrimary;
        int firstMatches = initiatorFirst ? matches.Initiator : matches.Recipient;
        int secondMatches = initiatorFirst ? matches.Recipient : matches.Initiator;
        bool firstIsPlayer = (initiatorFirst ? Session.Request.InitiatorSeat : Session.Request.RecipientSeat) == _playerSeat;
        bool secondIsPlayer = (initiatorFirst ? Session.Request.RecipientSeat : Session.Request.InitiatorSeat) == _playerSeat;
        var cycle = new bool[firstMatches + secondMatches];
        var nextTicket = 0;
        // 47FC70 alternates match tickets starting at the second participant in the current animation.
        int maximumMatches = Math.Max(firstMatches, secondMatches);

        for (var matchIndex = 0; matchIndex < maximumMatches; matchIndex++)
        {
            if (matchIndex < secondMatches)
                cycle[nextTicket++] = secondIsPlayer;

            if (matchIndex < firstMatches)
                cycle[nextTicket++] = firstIsPlayer;
        }

        _preferenceHeartCycle = cycle;
    }

    private void EmitPreferenceHearts(InputEventMouseMotion motion)
    {
        if (Session.Ending || _preferenceHeartLayer is null || _preferenceHeartCycle.Length == 0)
            return;

        // The scene receives raw viewport input before GUI controls consume it.
        // Convert both endpoints so high-resolution canvas stretching does not
        // move the feedback away from the pointer or change its logical density.
        Transform2D inverse = GetGlobalTransformWithCanvas().AffineInverse();
        Vector2 pathStart = inverse * (motion.Position - motion.Relative);
        Vector2 pathEnd = inverse * motion.Position;
        Vector2 delta = pathEnd - pathStart;
        float pathLength = delta.Length();

        if (pathLength <= 0)
            return;

        Vector2 direction = delta / pathLength;
        float directionAngle = direction.Angle() + Mathf.Pi;
        float spreadFactor = _preferenceHeartCycle.Length + 1;
        float minimumAngle = -PreferenceHeartAngleSpread * spreadFactor;
        float maximumAngle = PreferenceHeartAngleSpread * spreadFactor;
        float minimumSpeed = MinimumPreferenceHeartSpeed * spreadFactor;
        float maximumSpeed = MaximumPreferenceHeartSpeed * spreadFactor;
        float spacing = PreferenceHeartSpacing / _preferenceHeartCycle.Length;
        float distance = _preferenceHeartDistance;
        Window window = GetWindow();
        float resolutionScale = window.Size.X / Size.X;
        float stretchScale = window.GetStretchTransform().Scale.X;
        // 48B2E0 and 613910 each apply the native width/1280 scale.
        float heartSizePixels = PreferenceHeartSize * resolutionScale * resolutionScale / stretchScale;
        Vector2 heartSize = Vector2.One * heartSizePixels;
        Vector2 center = heartSize / 2;

        while (distance < pathLength)
        {
            bool player = _preferenceHeartCycle[_preferenceHeartIndex];
            Texture2D? texture = player ? _playerHeart : _partnerHeart;

            if (texture is not null)
            {
                float angleDraw = Random.Shared.NextSingle();
                float spread = Mathf.Lerp(minimumAngle, maximumAngle, angleDraw);
                float angle = directionAngle + Mathf.DegToRad(spread);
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
                    UseParentMaterial = true
                };

                _preferenceHeartLayer.AddChild(image);
                Vector2 velocity = Vector2.FromAngle(angle) * speed;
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
        var seconds = (float)Math.Max(0, delta);

        for (int heartIndex = _preferenceHearts.Count - 1; heartIndex >= 0; heartIndex--)
        {
            PreferenceHeart heart = _preferenceHearts[heartIndex];
            // 48B420 uses the prior age for movement/appearance, then advances
            // age and damps velocity. These UI effects continue while playback is paused.
            heart.Image.Position += heart.Velocity * seconds;
            heart.Image.Scale = Vector2.One * (1 + PreferenceHeartScaleRate * heart.Age);
            float alpha = 1 - heart.Age;
            heart.Image.Modulate = new Color(1, 1, 1, alpha);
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

    private sealed class PreferenceHeart(TextureRect image, Vector2 velocity)
    {
        internal readonly TextureRect Image = image;
        internal float Age;
        internal Vector2 Velocity = velocity;
    }
}