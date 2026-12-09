using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// VR tables whose cabinet DMD showed the PuP pack's FullDMD under VPX 10.8.0 and stays dark under 10.8.1
// (vpinball/vpinball#4226): asked about before a VR launch, fixed in the table file with a backup kept.
public sealed partial class PlayViewModel
{
    /// <summary>
    /// Before a VR launch: offer to fix the table's PuP DMD when it needs it. Returns false if the user cancels
    /// the launch. Says nothing when the table doesn't need it, or VPX is older than 10.8.1 (which still
    /// shows the DMD the old way and wouldn't understand the fix).
    /// </summary>
    async Task<bool> OfferDmdFixAsync(InstalledItem item)
    {
        var path = item.Table.TablePath;
        if (!item.Table.IsVpx || !Settings.UsePupPlugin || !File.Exists(path))
        {
            return true;
        }

        if (Settings.DmdFixDeclined.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (PupPacks.StateOf(item.Table).Folders.Count == 0)
        {
            return true;
        }

        if (!VrDmdFix.EngineSupportsFix(VpxSetup.InstalledVersion(Settings)))
        {
            return true;
        }

        var flashers = await Task.Run(() => VrDmdFix.Find(path));
        if (flashers.Count == 0)
        {
            return true;
        }

        var dmds = flashers.Where(f => !f.Backglass).ToList();
        var screen = flashers.FirstOrDefault(f => f.Backglass);
        var what =
            dmds.Count > 0 && screen != null ? "DMD and backglass"
            : screen != null ? "backglass"
            : "DMD";
        var why = new List<string>();
        if (dmds.Count > 0)
        {
            why.Add(
                $"{item.Title}'s VR cabinet shows its PuP pack's DMD the way VPX 10.8.0 did it, which VPX 10.8.1 no longer "
                    + "supports, so the DMD stays dark. The fix changes one setting in the table file: the display "
                    + string.Join(", ", dmds.Select(f => $"\"{f.Name}\""))
                    + " shows VPX's Score View, where the PuP pack draws its DMD."
            );
        }
        if (screen != null)
        {
            why.Add(
                $"{item.Title}'s VR cabinet has a backglass screen made for VPX 10.8, which newer VPX leaves dark. The fix "
                    + $"turns the screen \"{screen.Name}\" into a display of the same size showing VPX's Backglass, where "
                    + "the PuP pack (or the table's backglass file) draws its backglass."
            );
        }

        // Short labels: four buttons fit on one row.
        List<string> buttons = ["FIX AND PLAY", "PLAY AS IS", "DON'T ASK AGAIN", "CANCEL"];
        var pick = await Ui.ChoiceAsync(
            $"This table's PuP {what} won't show in VR",
            string.Join("\n\n", why)
                + "\n\n"
                + "The original file is kept next to the table, and the table's MORE menu can put it back.\n\n"
                + "Don't ask again: only for this table.",
            [.. buttons]
        );
        switch (pick < 0 ? "CANCEL" : buttons[pick])
        {
            case "FIX AND PLAY":
                App.Library.PlayStatus = $"Fixing {item.Title}'s {what}…";
                try
                {
                    await Task.Run(() => VrDmdFix.Apply(path));
                }
                catch (Exception e)
                {
                    var go = await Ui.ChoiceAsync(
                        "The fix didn't work",
                        $"The table wasn't changed: {e.Message}",
                        ["PLAY ANYWAY", "CANCEL"]
                    );
                    return go == 0;
                }
                item.HasDmdFix = true;
                return true;
            case "DON'T ASK AGAIN":
                Settings.DmdFixDeclined.Add(path);
                Settings.Save();
                item.DmdFixDeclined = true;
                return true;
            case "PLAY AS IS":
                return true;
            default:
                return false;
        }
    }

    [RelayCommand]
    async Task UndoDmdFix(InstalledItem item)
    {
        var path = item.Table.TablePath;
        try
        {
            // A table update since the fix brought a new, unfixed file: the backup is an older version, not its original
            // (unless only the backglass screen is left of a table whose DMD was fixed before: VrDmdFix.BackupIsOriginal).
            if (
                await Task.Run(() =>
                        VrDmdFix.Find(path) is { Count: > 0 } needed
                        && !VrDmdFix.BackupIsOriginal(path, needed)
                    )
                    .ConfigureAwait(true)
            )
            {
                File.Delete(VrDmdFix.BackupPath(path));
                App.Library.PlayStatus =
                    $"{item.Title} has been updated since the display fix; removed the old backup.";
            }
            else
            {
                VrDmdFix.Undo(path);
                if (!Settings.DmdFixDeclined.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    Settings.DmdFixDeclined.Add(path);
                    Settings.Save();
                }
                App.Library.PlayStatus =
                    $"Put {item.Title}'s original table file back. MORE → \"Fix the PuP displays for VR\" applies the fix again.";
            }
        }
        catch (Exception e)
        {
            App.Library.PlayStatus = "Couldn't undo the display fix: " + e.Message;
            return;
        }
        item.HasDmdFix = false;
        item.DmdFixDeclined = true;
    }

    /// <summary>
    /// From the MORE menu, for a table whose fix was undone or declined: apply it now (no dialog, it was asked
    /// for). VPX's version and the PuP pack aren't checked here: the user knows they want it.
    /// </summary>
    [RelayCommand]
    async Task ApplyDmdFix(InstalledItem item)
    {
        var path = item.Table.TablePath;
        Settings.DmdFixDeclined.RemoveAll(p =>
            string.Equals(p, path, StringComparison.OrdinalIgnoreCase)
        );
        Settings.Save();
        item.DmdFixDeclined = false;
        try
        {
            var fixedOnes = await Task.Run(() => VrDmdFix.Apply(path));
            if (fixedOnes.Count == 0)
            {
                App.Library.PlayStatus =
                    $"{item.Title} doesn't need the PuP display fix (no PuP DMD or backglass screen set up the VPX 10.8 way).";
                return;
            }
            item.HasDmdFix = true;
            App.Library.PlayStatus =
                $"Fixed {item.Title}'s PuP displays for VR; the original is kept and MORE can put it back.";
        }
        catch (Exception e)
        {
            App.Library.PlayStatus =
                "The display fix didn't work; the table wasn't changed: " + e.Message;
        }
    }
}
