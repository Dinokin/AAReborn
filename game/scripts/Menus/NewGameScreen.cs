using Godot;

public partial class NewGameScreen : ClassMenuScreen
{
    public event Action? ConfirmRequested;

    private LineEdit _university = null!;
    private LineEdit _year = null!;
    private LineEdit _classNumber = null!;
    private TextureButton _done = null!;

    public override void _Ready()
    {
        base._Ready();
        _university = GetNode<LineEdit>("University");
        _year = GetNode<LineEdit>("Year");
        _classNumber = GetNode<LineEdit>("ClassNumber");
        _done = GetNode<TextureButton>("Done");
        _university.TextChanged += _ => UpdateForm();
        _year.TextChanged += value => FilterNumber(value, _year);
        _classNumber.TextChanged += value => FilterNumber(value, _classNumber);
        _done.Pressed += () =>
        {
            if (!_done.Disabled)
            {
                ConfirmRequested?.Invoke();
            }
        };
        UpdateForm();
    }

    private void FilterNumber(string value, LineEdit field)
    {
        if (value.Length > 0 && !"123456789".Contains(value, StringComparison.Ordinal))
        {
            field.Text = "";
        }

        UpdateForm();
    }

    private void UpdateForm()
    {
        _done.Disabled = _university.Text.StripEdges().Length == 0 || _year.Text.Length == 0 || _classNumber.Text.Length == 0;
        RefreshButtonArt(_done);
    }

    public ClassData CreateClass(IReadOnlyList<Club> clubs)
    {
        string computedUniversity = _university.Text.StripEdges();
        int computedYear = _year.Text[0] - '0';
        int computedClassNumber = _classNumber.Text[0] - '0';

        return new(
            computedUniversity,
            computedYear,
            computedClassNumber,
            clubs);
    }
}
