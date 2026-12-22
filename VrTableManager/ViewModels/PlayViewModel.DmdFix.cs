using CommunityToolkit.Mvvm.Input;
using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// VR tables whose cabinet DMD showed the PuP pack's FullDMD under VPX 10.8.0 and no longer works from 10.8.1
// (vpinball/vpinball#4226), or whose backglass screen no longer works in 10.9: asked about before a VR launch, fixed
// in the table file with a backup kept.
public sealed partial class PlayViewModel
{
    /// <summary>
    /// Before a VR launch: offer to fix the table's PuP DMD or backglass screen when it needs it. Returns false if the user cancels
    /// the launch. Says nothing when the table doesn't need it, or VPX is older than 10.8.1 (which still
    /// shows the DMD the old way and wouldn't understand the fix).
    /// </summary>
    async Task<bool> OfferDmdFixAsync(InstalledItem item)
    {
        var path = item.Table.TablePath;
        if (!item.Table.IsVpx || !File.Exists(path))
        {
            return true;
        }

        if (
            !Settings.OfferTableFixes
            || Settings.DmdFixDeclined.Contains(path, StringComparer.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        var (pup, b2s) = VrPatch.Sources(Settings, item.Table);
        if (!pup && !b2s)
        {
            return true;
        }

        if (!VrDmdFix.EngineSupportsFix(VpxSetup.InstalledVersion(Settings)))
        {
            return true;
        }

        // The pack's layout first: a pack that draws no backglass until it has one would get no offer this time.
        if (pup)
        {
            await Task.Run(() => Launcher.PreparePupLayouts(path, vr: true, Settings));
        }

        // The same choice goes to Apply, so it changes only what the dialog names.
        var flashers = await Task.Run(() => VrDmdFix.Find(path, dmds: pup, backglassFile: b2s));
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
                $"{item.Title}'s VR cabinet shows its PuP pack's DMD the way older VPX versions did it, which VPX no longer "
                    + "supports, so the DMD no longer works in VR. The patch changes one setting in the table file: the display "
                    + string.Join(", ", dmds.Select(f => $"\"{f.Name}\""))
                    + " shows VPX's Score View, where the PuP pack draws its DMD."
            );
        }
        if (screen is { WholeFront: true })
        {
            why.Add(
                $"{item.Title}'s VR cabinet has one panel for the whole front of the backbox. The patch turns the panel "
                    + $"\"{screen.Name}\" into a display, so "
                    + "the PuP pack's backglass"
                    + " fills all of it, with the DMD in "
                    + "front. The picture is stretched to fit, and the panel's speaker artwork is hidden."
            );
        }
        else if (screen is { Oversized: true })
        {
            why.Add(
                $"{item.Title}'s VR cabinet has a backglass panel bigger than the backglass VPX adds, so the PuP "
                    + $"pack's video has a border around it. The patch turns the panel \"{screen.Name}\" into a display, "
                    + "so the video fills all of it. The panel's artwork is hidden."
            );
        }
        else if (screen is { Art: true })
        {
            why.Add(
                $"{item.Title}'s VR cabinet has a backglass picture bigger than the backglass VPX adds, so the PuP "
                    + $"pack's video has a border around it. The patch turns the picture \"{screen.Name}\" into a display, "
                    + "so the video fills all of it. The table's flashing backglass lamps are hidden behind it."
            );
        }
        else if (screen != null)
        {
            why.Add(
                $"{item.Title}'s VR cabinet has a backglass screen made for an older VPX, which no longer works in newer ones. The patch "
                    + $"turns the screen \"{screen.Name}\" into a display of the same size showing VPX's Backglass, where "
                    + (
                        pup
                            ? "the PuP pack (or the table's backglass file) draws its backglass."
                            : "the table's backglass file (.directb2s) is drawn. Without the patch, the screen keeps showing the picture built into the table, if it has one."
                    )
            );
        }

        // Short labels: four buttons fit on one row.
        List<string> buttons = ["PATCH AND PLAY", "PLAY AS IS", "DON'T ASK AGAIN", "CANCEL"];
        var pick = await Ui.ChoiceAsync(
            (screen is { Art: true } || screen is { Oversized: true }) && dmds.Count == 0
                ? "VR patch: fill the backglass with this table's video?"
                : screen is { WholeFront: true } && dmds.Count == 0
                ? "VR patch: fill the backbox with this table's backglass?"
                : "This table needs a patch for VR play",
            string.Join("\n\n", why)
                + "\n\n"
                + "This patch is for VR play. The original file is kept next to the table, and the table's MORE menu can put it back.\n\n"
                + "Don't ask again: only for this table.",
            [.. buttons]
        );
        switch (pick < 0 ? "CANCEL" : buttons[pick])
        {
            case "PATCH AND PLAY":
                App.Status.Text = $"Patching {item.Title} for VR play ({what})…";
                try
                {
                    await Task.Run(() => VrDmdFix.Apply(path, dmds: pup, backglassFile: b2s));
                }
                catch (Exception e)
                {
                    var go = await Ui.ChoiceAsync(
                        "The VR patch didn't work",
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
            // (unless the fix left a part alone at the time, and nothing else has changed: VrDmdFix.BackupIsOriginal).
            if (
                await Task.Run(() =>
                        VrDmdFix.Find(path).Count > 0 && !VrDmdFix.BackupIsOriginal(path)
                    )
                    .ConfigureAwait(true)
            )
            {
                File.Delete(VrDmdFix.BackupPath(path));
                App.Status.Text =
                    $"{item.Title} has been updated since the VR patch; removed the old backup.";
            }
            else
            {
                VrDmdFix.Undo(path);
                if (!Settings.DmdFixDeclined.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    Settings.DmdFixDeclined.Add(path);
                    Settings.Save();
                }
                App.Status.Text =
                    $"Put {item.Title}'s original table file back. MORE → \"Apply the VR patch\" patches it again.";
            }
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't undo the VR patch: " + e.Message;
            return;
        }
        item.HasDmdFix = false;
        item.DmdFixDeclined = true;
    }

    /// <summary>
    /// From the MORE menu: apply the fix now, without a dialog. Offered for a table whose fix was undone or
    /// declined, and for any VPX table while the offers are off, so it checks what the offer checks.
    /// </summary>
    [RelayCommand]
    async Task ApplyDmdFix(InstalledItem item)
    {
        var path = item.Table.TablePath;
        if (!VrDmdFix.EngineSupportsFix(VpxSetup.InstalledVersion(Settings)))
        {
            App.Status.Text = "The VR patch needs VPX 10.9 or later.";
            return;
        }

        // Busy and listed as patching until it's written: a launch in between would ask about the patch again.
        if (_patching.Contains(path) || !App.Status.TryBeginBusy(path))
        {
            App.Status.Text = $"{item.Title} has a job running: try again in a moment.";
            return;
        }

        _patching.Add(path);
        App.Status.Text = $"Patching {item.Title} for VR play…";
        try
        {
            var (pup, b2s) = VrPatch.Sources(Settings, item.Table);
            // The pack's layout first, as before the offer: without a backglass in it there may be nothing to fix.
            if (pup)
            {
                await Task.Run(() => Launcher.PreparePupLayouts(path, vr: true, Settings));
            }
            var fixedOnes =
                pup || b2s
                    ? await Task.Run(() => VrDmdFix.Apply(path, dmds: pup, backglassFile: b2s))
                    : [];
            // Only now: after a failure the menu still offers the patch.
            Settings.DmdFixDeclined.RemoveAll(p =>
                string.Equals(p, path, StringComparison.OrdinalIgnoreCase)
            );
            Settings.Save();
            item.DmdFixDeclined = false;
            if (fixedOnes.Count == 0)
            {
                App.Status.Text =
                    $"{item.Title} has nothing for the VR patch to change, with the PuP pack or backglass file it has.";
                return;
            }
            item.HasDmdFix = true;
            PlaySession.Log($"{Path.GetFileName(path)}: patched for VR play");
            App.Status.Text =
                $"Patched {item.Title} for VR play; the original is kept and MORE can put it back.";
        }
        catch (Exception e)
        {
            PlaySession.Log($"{Path.GetFileName(path)}: the VR patch didn't work: {e.Message}");
            App.Status.Text = "The VR patch didn't work; the table wasn't changed: " + e.Message;
            await Ui.ChoiceAsync(
                "The VR patch didn't work",
                $"{item.Title} wasn't changed: {e.Message}",
                ["OK"]
            );
        }
        finally
        {
            _patching.Remove(path);
            App.Status.EndBusy(path);
        }
    }
}
