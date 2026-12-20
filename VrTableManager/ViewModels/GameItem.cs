using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VrTableManager.Models;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

public sealed class GameItem(VpsGame game, bool installed)
{
    public VpsGame Game { get; } = game;
    public string Title => Game.Name;

    // The spreadsheet sometimes has "imgUrl": "" — that's no picture, so fall through to a table file's.
    public string? ImgUrl =>
        (string.IsNullOrWhiteSpace(Game.ImgUrl) ? null : Game.ImgUrl)
        ?? Game.TableFiles?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.ImgUrl))?.ImgUrl;
    public bool IsInstalled { get; } = installed;
    public int VrCount =>
        Game.TableFiles?.Count(t => VpsCatalog.IsVpx(t) && VpsCatalog.IsVrReady(t)) ?? 0;

    // A VPX game with an FP release among its versions isn't a Future Pinball game; the version list names each one.
    public bool IsFpOnly =>
        Game.TableFiles?.Any(IsFp) == true && !Game.TableFiles.Any(VpsCatalog.IsVpx);
    public bool IsVr => VrCount > 0;
    public bool HasImage => !string.IsNullOrEmpty(ImgUrl);

    public string MakerYear =>
        string.Join(
            " · ",
            new[] { Game.Manufacturer, Game.Year?.ToString() }.Where(s =>
                !string.IsNullOrWhiteSpace(s)
            )
        );

    /// <summary>"JPSalas +4", like the reference catalog cards.</summary>
    public string AuthorsShort
    {
        get
        {
            var authors =
                Game.TableFiles?.SelectMany(t => t.Authors ?? []).Distinct().ToList() ?? [];
            return authors.Count switch
            {
                0 => "",
                1 => authors[0],
                _ => $"{authors[0]} +{authors.Count - 1}",
            };
        }
    }

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            var maker = string.Join(
                " ",
                new[] { Game.Manufacturer, Game.Year?.ToString() }.Where(s =>
                    !string.IsNullOrWhiteSpace(s)
                )
            );
            if (maker != "")
            {
                parts.Add(maker);
            }

            if (VrCount > 0)
            {
                parts.Add(VrCount == 1 ? "1 VR table" : $"{VrCount} VR tables");
            }

            if (IsFpOnly)
            {
                parts.Add("Future Pinball");
            }

            var remixes = Game.TableFiles?.Count(VpuRemix.IsRemix) ?? 0;
            if (remixes > 0)
            {
                parts.Add(remixes == 1 ? "1 VPU remix" : $"{remixes} VPU remixes");
            }

            if (IsInstalled)
            {
                parts.Add("✓ installed");
            }

            return string.Join(" · ", parts);
        }
    }

    public static bool IsFp(VpsTableFile t) =>
        string.Equals(t.TableFormat, "FP", StringComparison.OrdinalIgnoreCase);
}
