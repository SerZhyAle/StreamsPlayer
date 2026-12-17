namespace StreamsPlayer.Core;

/// <summary>
/// Channel rows indexed by the two ways <c>STREAM-LIBRARY-BACKUP</c> rule 22 finds one - the <c>USER-PLAYLIST</c>
/// comparison key, then the <c>STREAM-BANK</c> channel identity - so a lookup is a hash probe, not a scan of a bank that
/// holds tens of thousands of rows. Rows keep the order they were added in.
/// </summary>
internal sealed class LibraryBackupRowIndex
{
    private readonly Dictionary<string, List<StreamChannel>> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<StreamChannel>> _byIdentity = new(StringComparer.Ordinal);

    public LibraryBackupRowIndex(IEnumerable<StreamChannel>? rows = null)
    {
        foreach (var row in rows ?? [])
        {
            Add(row);
        }
    }

    public void Add(StreamChannel row)
    {
        var key = LibraryBackupAddress.ComparisonKey(row.Url);
        Bucket(_byKey, key).Add(row);
        Bucket(_byIdentity, LibraryBackupAddress.IdentityOfKey(key)).Add(row);
    }

    public void Remove(StreamChannel row)
    {
        var key = LibraryBackupAddress.ComparisonKey(row.Url);
        Bucket(_byKey, key).RemoveAll(item => item.Id == row.Id);
        Bucket(_byIdentity, LibraryBackupAddress.IdentityOfKey(key)).RemoveAll(item => item.Id == row.Id);
    }

    public StreamChannel? FindByKey(string key, Func<StreamChannel, bool>? accept = null) => First(_byKey, key, accept);

    public StreamChannel? FindByIdentity(string identity, Func<StreamChannel, bool>? accept = null) =>
        First(_byIdentity, identity, accept);

    /// <summary>The row of this exact address, else the first row of its channel identity.</summary>
    public StreamChannel? Find(string address)
    {
        var key = LibraryBackupAddress.ComparisonKey(address);
        return FindByKey(key) ?? FindByIdentity(LibraryBackupAddress.IdentityOfKey(key));
    }

    /// <summary>
    /// Rule 22, passes 1 and 2, for a catalog address: a row with this exact address (the published bank before an
    /// imported one), and only on a miss a row of the same channel identity.
    /// </summary>
    public static LibraryBackupReference? ResolveBank(
        LibraryBackupRowIndex published,
        LibraryBackupRowIndex imported,
        string address,
        Func<StreamChannel, bool>? offered = null)
    {
        var key = LibraryBackupAddress.ComparisonKey(address);
        if (published.FindByKey(key, offered) is { } exactRow)
        {
            return LibraryBackupReference.ForCatalog(exactRow.Url);
        }

        if (imported.FindByKey(key) is { } exactImport)
        {
            return LibraryBackupReference.ForChannel(exactImport.Id);
        }

        var identity = LibraryBackupAddress.IdentityOfKey(key);
        if (published.FindByIdentity(identity, offered) is { } row)
        {
            return LibraryBackupReference.ForCatalog(row.Url);
        }

        return imported.FindByIdentity(identity) is { } import
            ? LibraryBackupReference.ForChannel(import.Id)
            : null;
    }

    private static List<StreamChannel> Bucket(Dictionary<string, List<StreamChannel>> index, string key)
    {
        if (!index.TryGetValue(key, out var rows))
        {
            index[key] = rows = [];
        }

        return rows;
    }

    private static StreamChannel? First(
        Dictionary<string, List<StreamChannel>> index,
        string key,
        Func<StreamChannel, bool>? accept)
    {
        if (index.TryGetValue(key, out var rows))
        {
            foreach (var row in rows)
            {
                if (accept is null || accept(row))
                {
                    return row;
                }
            }
        }

        return null;
    }
}
