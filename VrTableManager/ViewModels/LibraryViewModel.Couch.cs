using VrTableManager.Services;

namespace VrTableManager.ViewModels;

// Couch mode's lists of tables (see CouchViewModel).
public sealed partial class LibraryViewModel
{
    const int CouchShortList = 30;

    /// <summary>
    /// The lists couch mode goes through: recently played, favourites, most played, every table, then your own
    /// collections and saved smart ones. Empty ones are left out.
    /// </summary>
    internal List<CouchRow> CouchRows()
    {
        var all = _allInstalled
            .OrderBy(i => LetterRails.SortKey(i.Title), StringComparer.OrdinalIgnoreCase)
            .ToList();
        List<CouchRow> rows =
        [
            new(
                "Recently played",
                [
                    .. all.Where(i => i.LastPlayed != null)
                        .OrderByDescending(i => i.LastPlayed)
                        .Take(CouchShortList),
                ],
                Alphabetical: false
            ),
            new("Favourites", [.. all.Where(i => i.IsFavourite)]),
            new(
                "Most played",
                [
                    .. all.Where(i => i.Plays > 0)
                        .OrderByDescending(i => i.Plays)
                        .ThenByDescending(i => i.LastPlayed)
                        .Take(CouchShortList),
                ],
                Alphabetical: false
            ),
            new("All tables", all),
        ];
        rows.AddRange(
            _collections.Collections.Select(c => new CouchRow(
                c.Name,
                [.. all.Where(i => c.Contains(i.Table.TablePath))]
            ))
        );
        rows.AddRange(
            _collections.Smart.Select(r => new CouchRow(
                r.Name,
                [.. all.Where(i => SmartCollections.Matches(r, SmartTableOf(i), _collections))]
            ))
        );
        rows.RemoveAll(r => r.Items.Count == 0);
        return rows;
    }
}
