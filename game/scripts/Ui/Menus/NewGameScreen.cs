using System.Globalization;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Menus;

public partial class NewGameScreen : ClassSetupScreen
{
    // DEVIATION: the original eight-character input left room in the save header for longer names.
    private const int UniversityLimit = ClassSaveFile.UniversityNameBytes - 1;
    private const int NumberDigits = 5;
    private LineEdit _classNumber = null!;
    private Label _count = null!;
    private LineEdit _university = null!;
    private LineEdit _year = null!;

    public event Action? ConfirmRequested;

    public override void _Ready()
    {
        BuildFrame(TextFor("title.new_game", "New Game"), TextFor("clubs.heading", "Club Setup") + " ›", new Vector2(640, 544));
        Panel form = Card(this, TextFor("new.create", "Create a class"), new Rect2(372, 244, 536, 252));
        UiLayout.Anchor(form, LayoutPreset.Center);
        form.Name = "Form";
        string university = TextFor("new.university", "Name");
        Caption(form, university, new Rect2(22, 61, 354, 30));
        _count = Caption(form, "", new Rect2(378, 61, 136, 30), 15);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _university = Field(form, university, new Rect2(22, 94, 492, 46), UniversityLimit);
        _university.Name = "University";
        _university.TextChanged += _ => UpdateForm();
        _year = Stepper(form, "Year", TextFor("new.year", "Year"), 22);
        _classNumber = Stepper(form, "ClassNumber", TextFor("new.number", "Number"), 276);
        Done.Pressed += () => ConfirmRequested?.Invoke();
        UpdateForm();
        _university.GrabFocus();
    }

    private LineEdit Stepper(Control form, string name, string caption, int left)
    {
        // DEVIATION: original required two empty numeric fields. Start both at 1 so each stepper has a valid initial state.
        Caption(form, caption, new Rect2(left, 148, 238, 30));

        var decrease = new Button
        {
            Name = name + "Decrease",
            Text = "−",
            AccessibilityName = caption + " −"
        };

        var increase = new Button
        {
            Name = name + "Increase",
            Text = "+",
            AccessibilityName = caption + " +"
        };

        Place(form, decrease, new Rect2(left, 181, 46, 48));
        LineEdit field = Field(form, caption, new Rect2(left + 49, 181, 140, 48), NumberDigits);
        field.Name = name;
        field.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number;
        field.Alignment = HorizontalAlignment.Center;
        field.Text = "1";
        field.SelectAllOnFocus = true;
        Place(form, increase, new Rect2(left + 192, 181, 46, 48));
        decrease.Pressed += () => Step(-1);
        increase.Pressed += () => Step(1);
        field.TextChanged += Validate;
        decrease.Disabled = true;

        return field;

        void Step(int direction)
        {
            int next = Math.Clamp(Number(field.Text) + direction, 1, ClassData.MaximumClassNumber);
            field.Text = next.ToString(CultureInfo.InvariantCulture);
            Validate(field.Text);
        }

        void Validate(string number)
        {
            int parsed = Number(number);

            if (parsed == 0 && number.Length > 0)
                field.Text = "";

            decrease.Disabled = parsed <= 1;
            increase.Disabled = parsed == ClassData.MaximumClassNumber;
            UpdateForm();
        }
    }

    private static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= ClassData.MaximumClassNumber ? number : 0;

    private void UpdateForm()
    {
        string name = _university.Text.StripEdges();
        bool fits = UpdateNameCount(_count, name, UniversityLimit);
        EnableDone(fits && !string.IsNullOrWhiteSpace(name) && _year.Text.Length > 0 && _classNumber.Text.Length > 0);
    }

    internal static string? ClassNameError(ClassData draft)
    {
        if (ClassSaveFile.ValidateHeaderNames(draft) is not { } error)
            return null;

        return error.Field switch
        {
            ClassHeaderNameField.University => "Enter a university name that fits AA2's character set and length limit.",
            ClassHeaderNameField.Club => $"The club name \"{error.Name}\" must fit AA2's character set and length limit.",
            _ => throw new ArgumentOutOfRangeException(nameof(error))
        };
    }

    public ClassData CreateClass(IReadOnlyList<Club> clubs)
    {
        string universityName = _university.Text.StripEdges();

        return new ClassData(universityName, Number(_year.Text), Number(_classNumber.Text), clubs);
    }
}