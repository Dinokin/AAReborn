using Godot;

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
        var matches = Session.CurrentPreferenceMatches(style);
        int matchCount = matches.Initiator + matches.Recipient;
        var cycle = new List<bool>(matchCount);
        // Native 47FC70 starts with the second participant, then alternates
        // while each participant still has unmatched preference tickets.
        int maximumMatches = Math.Max(matches.Initiator, matches.Recipient);
        for (int index = 0; index < maximumMatches; index++)
        {
            if (index < matches.Recipient)
            {
                global::System.Collections.Generic.List<bool> receiverCycle = cycle;
                bool computedItem = _request.RecipientSeat == _playerSeat;
                receiverCycle.Add(computedItem);
            }

            if (index < matches.Initiator)
            {
                global::System.Collections.Generic.List<bool> receiverCycle2 = cycle;
                bool computedItem2 = _request.InitiatorSeat == _playerSeat;
                receiverCycle2.Add(computedItem2);
            }
        }
        _preferenceHeartCycle = cycle.ToArray();
    }

    private void EmitPreferenceHearts(InputEventMouseMotion motion)
    {
        if (_ending || _preferenceHeartLayer is null || _preferenceHeartCycle.Length == 0)
        {
            return;
        }
        // The scene receives raw viewport input before GUI controls consume it.
        // Convert both endpoints so high-resolution canvas stretching does not
        // move the feedback away from the pointer or change its logical density.
        var inverse = GetGlobalTransformWithCanvas().AffineInverse();
        var start = inverse * (motion.Position - motion.Relative);
        var end = inverse * motion.Position;
        var delta = end - start;
        float length = delta.Length();
        if (length <= 0)
        {
            return;
        }

        var direction = delta / length;
        float spacing = PreferenceHeartSpacing / _preferenceHeartCycle.Length;
        float distance = _preferenceHeartDistance;
        var window = GetWindow();
        float resolutionScale = (float)window.Size.X / FrameSize.X;
        float stretchScale = window.GetStretchTransform().Scale.X;
        // 48B2E0 and 613910 each apply the native width/1280 scale.
        float size = PreferenceHeartSize * resolutionScale * resolutionScale / stretchScale;
        var heartSize = Vector2.One * size;
        var center = heartSize / 2;
        while (distance < length)
        {
            bool player = _preferenceHeartCycle[_preferenceHeartIndex];
            var texture = player ? _playerHeart : _partnerHeart;
            if (texture is not null)
            {
                float factor = _preferenceHeartCycle.Length + 1;
                float minimumAngle = -PreferenceHeartAngleSpread * factor;
                float maximumAngle = PreferenceHeartAngleSpread * factor;
                float angleDraw = Random.Shared.NextSingle();
                float spread = Mathf.Lerp(minimumAngle, maximumAngle, angleDraw);
                float angle = direction.Angle() + Mathf.Pi + Mathf.DegToRad(spread);
                float minimumSpeed = MinimumPreferenceHeartSpeed * factor;
                float maximumSpeed = MaximumPreferenceHeartSpeed * factor;
                float speedDraw = Random.Shared.NextSingle();
                float speed = Mathf.Lerp(minimumSpeed, maximumSpeed, speedDraw);
                var image = new TextureRect
                {
                    Name = player ? "PlayerHeart" : "PartnerHeart",
                    Texture = texture,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Position = start + direction * distance - center,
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
        _preferenceHeartDistance = distance - length;
    }

    private void TickPreferenceHearts(double delta)
    {
        float seconds = (float)Math.Max(0, delta);
        for (int index = _preferenceHearts.Count - 1; index >= 0; index--)
        {
            var heart = _preferenceHearts[index];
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
                _preferenceHearts.RemoveAt(index);
            }
        }
    }
}
