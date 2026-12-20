using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class ToyFilesTests : SmokeBase
{
    [Fact]
    public void PrunesSavedToys()
    {
        // The saved 3D toys within Setup's size (ToyFiles.Prune): the files used longest ago go, never the one just
        // written, and with no limit nothing goes.
        {
            var toyDir = Directory.CreateTempSubdirectory("vrtm-toys-").FullName;
            var now = DateTime.UtcNow;
            string Toy(string name, int kb, int minutesAgo)
            {
                var f = Path.Combine(toyDir, name + ".toys");
                File.WriteAllBytes(f, new byte[kb * 1024]);
                File.SetLastWriteTimeUtc(f, now.AddMinutes(-minutesAgo));
                return f;
            }
            var oldest = Toy("a", 400, 30);
            var older = Toy("b", 400, 20);
            var newest = Toy("c", 400, 10);
            var justWritten = Toy("d", 400, 40); // written now, but its date says otherwise: kept as `keep`
            Check(ToyFiles.Prune(0, null, toyDir) == 0, "toy cache: no limit deletes nothing");
            var dropped = ToyFiles.Prune(1000 * 1024, justWritten, toyDir);
            Check(
                dropped == 2
                    && !File.Exists(oldest)
                    && !File.Exists(older)
                    && File.Exists(newest)
                    && File.Exists(justWritten)
                    && ToyFiles.SizeBytes(toyDir) == 800 * 1024,
                "toy cache: over its size, the tables used longest ago go, never the one just written"
            );
            Check(
                ToyFiles.ClearAll(toyDir) == 800 * 1024 && ToyFiles.SizeBytes(toyDir) == 0,
                "toy cache: clearing it deletes every table's toys"
            );

            // PREPARE TABLES first drops the toys it can't use (a table updated since, an older format): left in, they filled
            // the size chosen on Setup and nothing was prepared until the cache was cleared by hand.
            string Saved(string vpx)
            {
                var f = ToyFiles.FileFor(vpx, toyDir);
                File.WriteAllBytes(f, new byte[300 * 1024]);
                return f;
            }
            var updated = Path.Combine(toyDir, "Updated.vpx");
            var unchanged = Path.Combine(toyDir, "Unchanged.vpx");
            var notListed = Path.Combine(toyDir, "NotListed.vpx");
            var never = Path.Combine(toyDir, "NeverRead.vpx");
            var (fUpdated, fUnchanged, fNotListed) = (
                Saved(updated),
                Saved(unchanged),
                Saved(notListed)
            );
            var dropStale = ToyFiles.DropStale(
                [updated, unchanged, never],
                vpx => vpx != updated,
                toyDir
            );
            Check(
                dropStale == 1
                    && !File.Exists(fUpdated)
                    && File.Exists(fUnchanged)
                    && File.Exists(fNotListed)
                    && ToyFiles.SizeBytes(toyDir) == 600 * 1024,
                "toy cache: PREPARE TABLES drops toys saved for an older copy of their table, so they don't fill the space"
            );
            Directory.Delete(toyDir, true);
        }
    }
}
