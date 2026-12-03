using Apg.Core;
using Apg.Edge.Api;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng audit_log (giữ 1 năm, 06 mục 6.3): ai làm gì, lúc nào, với cái gì.</summary>
public sealed class AuditStore(Database db, TimeProvider time)
{
    public void Log(string actor, string action, string? target, string? details = null)
    {
        using var c = db.Open();
        c.Execute("INSERT INTO audit_log (id, ts, actor, action, target, details) VALUES (@id, @ts, @actor, @action, @target, @details)",
            new { id = Ids.New("aud", time), ts = Database.Iso(time.GetUtcNow()), actor, action, target, details });
    }

    public IReadOnlyList<AuditEntryDto> List(DateTimeOffset? from, DateTimeOffset? to, int limit)
    {
        using var c = db.Open();
        return [.. c.Query<(string Id, string Ts, string Actor, string Action, string? Target, string? Details)>(
                "SELECT id, ts, actor, action, target, details FROM audit_log WHERE (@from IS NULL OR ts >= @from) AND (@to IS NULL OR ts < @to) ORDER BY id DESC LIMIT @limit",
                new { from = Database.Iso(from), to = Database.Iso(to), limit })
            .Select(r => new AuditEntryDto(r.Id, DateTimeOffset.Parse(r.Ts, System.Globalization.CultureInfo.InvariantCulture), r.Actor, r.Action, r.Target, r.Details))];
    }

    public void Purge(DateTimeOffset now)
    {
        using var c = db.Open();
        c.Execute("DELETE FROM audit_log WHERE ts < @t", new { t = Database.Iso(now.AddYears(-1)) });
    }
}
