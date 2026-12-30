using Microsoft.EntityFrameworkCore;

using TaskFlow.Persistence;
using TaskFlow.Persistence.Entities;

namespace TaskFlow.Coordinator.Templates;

internal static class TemplateLocks
{
  public static async Task<Template?> LockAsync(TaskFlowDbContext db, Guid templateId, CancellationToken ct)
  {
    var locked = await db.Templates
      .FromSql($"select * from templates where id = {templateId} for update")
      .ToListAsync(ct);
    return locked is [var template] ? template : null;
  }
}
