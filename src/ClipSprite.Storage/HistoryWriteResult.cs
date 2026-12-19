namespace ClipSprite.Storage;

/// <summary>The outcome of <see cref="HistoryStore.Upsert"/>.</summary>
/// <param name="Id">The row id, new or existing.</param>
/// <param name="Created">
/// True when the row did not exist before; false when an existing row was
/// refreshed and moved to the front.
/// </param>
public readonly record struct HistoryWriteResult(long Id, bool Created);
