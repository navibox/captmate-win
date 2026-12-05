using System.Globalization;
using System.Text;

namespace CaptMate.Core.Mooring;

/// <summary>Creates a portable CSV export of persisted operator-controlled mooring phase events.</summary>
public static class MooringAuditCsv
{
    public static string Export(Guid sessionId, IReadOnlyList<MooringPhaseEvent> history)
    {
        if (sessionId == Guid.Empty)
            throw new ArgumentException("A valid mooring session ID is required.", nameof(sessionId));
        ArgumentNullException.ThrowIfNull(history);

        var builder = new StringBuilder();
        builder.AppendLine("SessionId,Sequence,Timestamp,FromPhase,ToPhase,Note");
        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            if (entry.SessionId != sessionId)
                throw new ArgumentException("Mooring history contains an event from another session.", nameof(history));
            if (!Enum.IsDefined(entry.From) || !Enum.IsDefined(entry.To) || entry.Timestamp == default)
                throw new ArgumentException("Mooring history contains an invalid event.", nameof(history));

            AppendRow(builder,
                sessionId.ToString("D"),
                (index + 1).ToString(CultureInfo.InvariantCulture),
                entry.Timestamp.ToString("O", CultureInfo.InvariantCulture),
                entry.From.ToString(),
                entry.To.ToString(),
                entry.Note ?? string.Empty);
        }

        return builder.ToString();
    }

    private static void AppendRow(StringBuilder builder, params string[] fields)
    {
        for (var index = 0; index < fields.Length; index++)
        {
            if (index > 0) builder.Append(',');
            builder.Append('"').Append(fields[index].Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }
        builder.AppendLine();
    }
}
