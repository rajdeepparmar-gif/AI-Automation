using MyCompany.Application.Abstractions;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Persistence.Repositories;

public sealed class AuditLogWriter(AppDbContext dbContext) : IAuditLogWriter
{
    public async Task WriteAsync(AuthAuditLog entry, CancellationToken ct)
    {
        dbContext.AuthAuditLogs.Add(entry);
        await dbContext.SaveChangesAsync(ct);
    }
}
