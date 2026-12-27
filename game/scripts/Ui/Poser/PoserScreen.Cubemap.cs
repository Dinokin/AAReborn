using System.Text.RegularExpressions;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int FaceThumbnailSize = 64;
    private CardSheet? _cubemapSheet;

    private void ChooseCubemap()
    {
        EndInteraction();
        CardSheet sheet = EditorDialogs.OpenSheet(this, new EditorDialogs.SheetOptions("Six-face skybox", new Vector2I(426, 270)), () => _cubemapSheet = null);
        _cubemapSheet = sheet;
        PoserCubeSources draft = _environment.CubeSources ?? new PoserCubeSources();
        var candidates = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        var grid = new GridContainer
        {
            Columns = 3
        };

        sheet.Content.AddChild(grid);
        var slots = new (TextureRect Preview, MenuButton Choose)[PoserCubeSources.Faces.Length];

        foreach (PoserCubeFace face in PoserCubeSources.Faces)
        {
            var cell = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };

            grid.AddChild(cell);

            var preview = new TextureRect
            {
                CustomMinimumSize = new Vector2(FaceThumbnailSize, FaceThumbnailSize),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
            };

            cell.AddChild(preview);
            string axis = PoserCubeSources.Label(face);

            var choose = new MenuButton
            {
                Text = $"{axis}   Choose…",
                ClipText = true,
                Flat = false,
                AccessibilityName = $"Choose skybox face {axis}"
            };

            cell.AddChild(choose);
            slots[(int)face] = (preview, choose);
            choose.AboutToPopup += OpenFaceMenu;
            choose.GetPopup().IdPressed += PickFace;

            if (draft[face].Length != 0)
                ShowFace(face, draft[face]);

            void OpenFaceMenu()
            {
                PopupMenu menu = choose.GetPopup();
                menu.Clear();
                menu.AddItem("Browse…", 0);

                if (candidates.Count > 0)
                    menu.AddSeparator();

                for (var index = 0; index < candidates.Count; index++)
                    menu.AddItem(names[candidates[index]], index + 1);
            }

            void PickFace(long id)
            {
                sheet.Error.Hide();

                if (id == 0)
                    PickFile($"Choose skybox face {axis}", SkyImageFilters, path => ShowFace(face, path));
                else
                    ShowFace(face, candidates[(int)id - 1]);
            }
        }

        EditorDialogs.DialogAction(sheet, "Choose images…").Pressed += PickBatch;
        EditorDialogs.DialogAction(sheet, "Apply").Pressed += Apply;

        void PickBatch()
        {
            FileDialog dialog = CreateFileDialog("Choose skybox face images", SkyImageFilters, FileDialog.FileModeEnum.OpenFiles);
            dialog.FilesSelected += MatchBatch;
            dialog.PopupCenteredRatio(0.7f);

            void MatchBatch(string[] paths)
            {
                dialog.QueueFree();
                sheet.Error.Hide();
                var matches = new Dictionary<PoserCubeFace, string?>();
                var assigned = 0;

                try
                {
                    foreach (string path in paths)
                    {
                        using var source = new PoserAssetSource(path);
                        AddCandidate(path, source.Name);

                        if (MatchFilename(source.Name) is { } face && !matches.TryAdd(face, path))
                            matches[face] = null;
                    }

                    foreach ((PoserCubeFace face, string? path) in matches)
                    {
                        if (path is null)
                            continue;

                        ShowFace(face, path);
                        assigned++;
                    }

                    if (assigned < paths.Length && !sheet.Error.Visible)
                        sheet.ShowError("Some filenames have no unique face. Choose them from the face menus.");
                }
                catch (Exception error) when (IsFileError(error))
                {
                    sheet.ShowError(error.Message);
                }
            }
        }

        void AddCandidate(string path, string name)
        {
            if (names.TryAdd(path, name))
                candidates.Add(path);
        }

        void ShowFace(PoserCubeFace face, string path)
        {
            draft = draft.Assign(face, path);
            (TextureRect preview, MenuButton choose) = slots[(int)face];
            string axis = PoserCubeSources.Label(face);
            choose.TooltipText = path;

            try
            {
                using var image = new Image();
                string name = PoserSky.LoadFace(image, path, face);
                AddCandidate(path, name);
                choose.Text = $"{axis}   {name}";

                if (image.GetWidth() > FaceThumbnailSize)
                    image.Resize(FaceThumbnailSize, FaceThumbnailSize);

                preview.Texture = ImageTexture.CreateFromImage(image);
            }
            catch (Exception error) when (IsFileError(error))
            {
                preview.Texture = null;
                choose.Text = $"{axis}   Relink…";
                sheet.ShowError(error.Message);
            }
        }

        void Apply()
        {
            try
            {
                PoserEnvironment settings = _environment with
                {
                    Sky = PoserSkyKind.Cubemap,
                    PanoramaSource = "",
                    CubeSources = draft
                };

                Sky? sky = PoserSky.Create(settings);

                foreach (PoserCubeFace face in PoserCubeSources.Faces)
                {
                    try
                    {
                        PoserAssetSource.RememberPick(draft[face]);
                    }
                    catch (Exception error) when (IsFileError(error))
                    {
                        throw new InvalidDataException($"{PoserCubeSources.Label(face)}: {error.Message}", error);
                    }
                }

                EditEnvironment(settings, sky);
                sheet.Close();
                RefreshInspector();
            }
            catch (Exception error) when (IsFileError(error))
            {
                sheet.ShowError(error.Message);
            }
        }
    }

    [GeneratedRegex(@"(?<![a-z0-9])(?:(?:pos|neg|p|n)[xyz]|[xyz][+−-])(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AxisToken();

    private static PoserCubeFace? MatchFilename(string filename)
    {
        Match token = AxisToken().Match(Path.GetFileNameWithoutExtension(filename));

        if (!token.Success || token.NextMatch().Success)
            return null;

        return token.Value.ToLowerInvariant() switch
        {
            "posx" or "px" or "x+" => PoserCubeFace.PositiveX,
            "negx" or "nx" or "x-" or "x−" => PoserCubeFace.NegativeX,
            "posy" or "py" or "y+" => PoserCubeFace.PositiveY,
            "negy" or "ny" or "y-" or "y−" => PoserCubeFace.NegativeY,
            "posz" or "pz" or "z+" => PoserCubeFace.PositiveZ,
            "negz" or "nz" or "z-" or "z−" => PoserCubeFace.NegativeZ,
            _ => throw new InvalidOperationException("Unrecognized cube face token.")
        };
    }
}