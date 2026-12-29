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
    private float _beatPhase;
    private float _beatsPerSecond;
    private Texture2D? _heartFill;
    private Texture2D? _heartGradient;
    private Texture2D? _heartOutline;
    private TextureRect? _mobileHeart;
    private Texture2D? _partnerHeart;
    private Texture2D? _playerHeart;
    private int _preferenceHeartCount;
    private bool[] _preferenceHeartCycle = [];
    private float _preferenceHeartDistance;
    private int _preferenceHeartIndex;
    private Control? _preferenceHeartLayer;

    private List<PreferenceHeart> _preferenceHearts = null!;

    private void InitializeMobileHeart()
    {
        _heartOutline = GD.Load<Texture2D>("res://game/textures/svgs/heart-outline.svg");
        _heartFill = GD.Load<Texture2D>("res://game/textures/svgs/heart-fill.svg");
        _heartGradient = GD.Load<Texture2D>("res://game/textures/svgs/heart-gradient.svg");

        var ring = new PeriodRing();
        AddChild(ring);
        ring.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop, LayoutPresetMode.KeepSize);
        ring.Position = new Vector2(ring.Position.X, _insets.Top);
        float diameter = ring.Size.X;
        ring.PivotOffset = new Vector2(diameter / 2, 0);
        ring.Scale = Vector2.One * (IconSize / diameter);

        const int heartSize = 18;

        _mobileHeart = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = Vector2.One * heartSize,
            PivotOffset = Vector2.One * (heartSize / 2f)
        };

        ring.AddChild(_mobileHeart);
        _mobileHeart.SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);
    }

    private void RefreshMobileHeart(CampusEncounterSession.PreferenceMatches matches)
    {
        const int male = 0;
        bool blueInitiator = Session.Initiator.Gender == Session.Recipient.Gender ? Session.Request.RecipientSeat != _playerSeat : Session.Initiator.Gender == male;
        bool blue = (blueInitiator ? matches.Initiator : matches.Recipient) > 0;
        bool pink = (blueInitiator ? matches.Recipient : matches.Initiator) > 0;

        if (blue == pink)
        {
            _mobileHeart!.Texture = blue ? _heartGradient : _heartOutline;
            _mobileHeart.Modulate = Colors.White;
        }
        else
        {
            _mobileHeart!.Texture = _heartFill;
            _mobileHeart.Modulate = blue ? new Color("50b6ff") : new Color("ff75ad");
        }

        _mobileHeart.Scale = Vector2.One;
        _beatPhase = 0;

        const float baseRate = 0.8f;
        const float ratePerMatch = 0.2f;
        const float maximumRate = 1.8f;
        _beatsPerSecond = _preferenceHeartCount == 0 ? 0 : Math.Min(maximumRate, baseRate + ratePerMatch * _preferenceHeartCount);
    }

    private void InitializePreferenceHearts()
    {
        if (_preferenceHeartLayer is not null || _mobileHeart is not null)
            return;

        if (UiStyle.Mobile)
        {
            InitializeMobileHeart();
            RefreshPreferenceHearts();

            return;
        }

        // 47BB50 loads the original UI sprites; 47FC70 emits them along the cursor path.
        _preferenceHearts = [];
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

        _preferenceHeartLayer.Draw += DrawPreferenceHearts;
        AddChild(_preferenceHeartLayer);
        _preferenceHeartLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshPreferenceHearts();
    }

    private void RefreshPreferenceHearts()
    {
        _preferenceHeartIndex = 0;

        CampusEncounterSession.PreferenceMatches matches = _style is null ? default : Session.CurrentPreferenceMatches;
        _preferenceHeartCount = matches.Initiator + matches.Recipient;

        if (_mobileHeart is not null)
        {
            RefreshMobileHeart(matches);

            return;
        }

        if (_preferenceHeartCount == 0)
            return;

        if (_preferenceHeartCycle.Length < _preferenceHeartCount)
            _preferenceHeartCycle = new bool[_preferenceHeartCount];

        bool initiatorFirst = Session.PlaybackRoles.InitiatorPrimary;
        int firstMatches = initiatorFirst ? matches.Initiator : matches.Recipient;
        int secondMatches = initiatorFirst ? matches.Recipient : matches.Initiator;
        bool firstIsPlayer = (initiatorFirst ? Session.Request.InitiatorSeat : Session.Request.RecipientSeat) == _playerSeat;
        bool secondIsPlayer = (initiatorFirst ? Session.Request.RecipientSeat : Session.Request.InitiatorSeat) == _playerSeat;
        var nextTicket = 0;
        // 47FC70 alternates match tickets starting at the second participant in the current animation.
        int maximumMatches = Math.Max(firstMatches, secondMatches);

        for (var matchIndex = 0; matchIndex < maximumMatches; matchIndex++)
        {
            if (matchIndex < secondMatches)
                _preferenceHeartCycle[nextTicket++] = secondIsPlayer;

            if (matchIndex < firstMatches)
                _preferenceHeartCycle[nextTicket++] = firstIsPlayer;
        }
    }

    private void EmitPreferenceHearts(InputEventMouseMotion motion)
    {
        if (Session.Ending || _preferenceHeartLayer is null || _preferenceHeartCount == 0)
            return;

        // The scene receives raw viewport input before GUI controls consume it.
        // Convert both endpoints so high-resolution canvas stretching does not
        // move the feedback away from the pointer or change its logical density.
        Transform2D inverse = GetGlobalTransformWithCanvas().AffineInverse();
        Vector2 position = motion.Position;
        Vector2 pathStart = inverse * (position - motion.Relative);
        Vector2 pathEnd = inverse * position;
        Vector2 delta = pathEnd - pathStart;
        float pathLength = delta.Length();

        if (pathLength <= 0)
            return;

        if (_preferenceHeartDistance >= pathLength)
        {
            _preferenceHeartDistance -= pathLength;

            return;
        }

        Vector2 direction = delta / pathLength;
        float directionAngle = direction.Angle() + Mathf.Pi;
        float spreadFactor = _preferenceHeartCount + 1;
        float minimumAngle = -PreferenceHeartAngleSpread * spreadFactor;
        float maximumAngle = PreferenceHeartAngleSpread * spreadFactor;
        float minimumSpeed = MinimumPreferenceHeartSpeed * spreadFactor;
        float maximumSpeed = MaximumPreferenceHeartSpeed * spreadFactor;
        float spacing = PreferenceHeartSpacing / _preferenceHeartCount;
        float distance = _preferenceHeartDistance;
        Window window = GetWindow();
        float resolutionScale = window.Size.X / Size.X;
        float stretchScale = window.GetStretchTransform().Scale.X;
        // 48B2E0 and 613910 each apply the native width/1280 scale.
        float heartSizePixels = PreferenceHeartSize * resolutionScale * resolutionScale / stretchScale;
        Vector2 heartSize = Vector2.One * heartSizePixels;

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

                Vector2 velocity = Vector2.FromAngle(angle) * speed;
                _preferenceHearts.Add(new PreferenceHeart(texture, pathStart + direction * distance, heartSize, velocity));
            }

            _preferenceHeartIndex = (_preferenceHeartIndex + 1) % _preferenceHeartCount;
            distance += spacing;
        }

        _preferenceHeartDistance = distance - pathLength;
        _preferenceHeartLayer.QueueRedraw();
    }

    private void TickPreferenceHearts(double delta)
    {
        if (_mobileHeart is not null)
        {
            if (_beatsPerSecond == 0)
                return;

            const float pulseDuration = 0.16f;
            const float secondPulse = 0.23f;
            const float firstGrowth = 0.13f;
            const float secondGrowth = 0.08f;
            float previousPhase = _beatPhase;
            _beatPhase = (_beatPhase + (float)delta * _beatsPerSecond) % 1;

            if (AtRest(previousPhase) && AtRest(_beatPhase))
                return;

            bool first = _beatPhase < secondPulse;
            float phase = first ? _beatPhase : _beatPhase - secondPulse;
            float pulse = phase < pulseDuration ? Mathf.Sin(Mathf.Pi * phase / pulseDuration) : 0;
            _mobileHeart.Scale = Vector2.One * (1 + (first ? firstGrowth : secondGrowth) * pulse);

            return;

            static bool AtRest(float phase) => phase >= pulseDuration && (phase < secondPulse || phase - secondPulse >= pulseDuration);
        }

        var seconds = (float)Math.Max(0, delta);

        if (_preferenceHearts.Count == 0)
            return;

        var expired = 0;

        for (var index = 0; index < _preferenceHearts.Count; index++)
        {
            PreferenceHeart heart = _preferenceHearts[index];
            heart.Position += heart.Velocity * seconds;
            heart.DisplayAge = heart.Age;
            heart.Age += seconds;
            heart.Velocity *= Math.Max(0, 1 - heart.Age * PreferenceHeartDamping);

            if (heart.Age > PreferenceHeartLifetime)
                expired++;
            else
                _preferenceHearts[index - expired] = heart;
        }

        if (expired != 0)
            _preferenceHearts.RemoveRange(_preferenceHearts.Count - expired, expired);

        _preferenceHeartLayer!.QueueRedraw();
    }

    private void DrawPreferenceHearts()
    {
        foreach (PreferenceHeart heart in _preferenceHearts)
        {
            Vector2 size = heart.Size * (1 + PreferenceHeartScaleRate * heart.DisplayAge);
            var bounds = new Rect2(heart.Position - size / 2, size);
            _preferenceHeartLayer!.DrawTextureRect(heart.Texture, bounds, false, new Color(1, 1, 1, 1 - heart.DisplayAge));
        }
    }

    private struct PreferenceHeart(Texture2D texture, Vector2 position, Vector2 size, Vector2 velocity)
    {
        internal readonly Texture2D Texture = texture;
        internal readonly Vector2 Size = size;
        internal Vector2 Position = position;
        internal Vector2 Velocity = velocity;
        internal float Age;
        internal float DisplayAge;
    }
}