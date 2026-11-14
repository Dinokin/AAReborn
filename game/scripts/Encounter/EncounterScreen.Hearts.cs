using Godot;

public partial class EncounterScreen
{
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
        var cycle = new List<bool>(matches.Initiator + matches.Recipient);
        // Native 47FC70 starts with the second participant, then alternates
        // while each participant still has unmatched preference tickets.
        for (int index = 0; index < Math.Max(matches.Initiator, matches.Recipient); index++)
        {
            if (index < matches.Recipient)
            {
                cycle.Add(_request.RecipientSeat == _playerSeat);
            }

            if (index < matches.Initiator)
            {
                cycle.Add(_request.InitiatorSeat == _playerSeat);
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
        float spacing = 250f / _preferenceHeartCycle.Length;
        float distance = _preferenceHeartDistance;
        while (distance < length)
        {
            bool player = _preferenceHeartCycle[_preferenceHeartIndex];
            var texture = player ? _playerHeart : _partnerHeart;
            if (texture is not null)
            {
                float factor = _preferenceHeartCycle.Length + 1;
                float angle = direction.Angle() + Mathf.Pi + Mathf.DegToRad(
                    Mathf.Lerp(-45 * factor, 45 * factor, Random.Shared.NextSingle()));
                float speed = Mathf.Lerp(30 * factor, 45 * factor, Random.Shared.NextSingle());
                var image = new TextureRect
                {
                    Name = player ? "PlayerHeart" : "PartnerHeart",
                    Texture = texture,
                    Position = start + direction * distance - new Vector2(5, 5),
                    Size = new(10, 10),
                    PivotOffset = new(5, 5),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    MouseFilter = MouseFilterEnum.Ignore,
                    UseParentMaterial = true,
                };
                _preferenceHeartLayer.AddChild(image);
                _preferenceHearts.Add(new(image, Vector2.FromAngle(angle) * speed));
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
            heart.Image.Scale = Vector2.One * (1 + 3.5f * heart.Age);
            heart.Image.Modulate = new Color(
                1,
                1,
                1,
                1 - heart.Age);
            heart.Age += seconds;
            heart.Velocity *= Math.Max(0, 1 - heart.Age * 0.1f);
            if (heart.Age > 1)
            {
                heart.Image.QueueFree();
                _preferenceHearts.RemoveAt(index);
            }
        }
    }
}
