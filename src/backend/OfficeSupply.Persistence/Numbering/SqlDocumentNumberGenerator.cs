using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OfficeSupply.Application.DocumentNumbering;

namespace OfficeSupply.Persistence.Numbering;

internal sealed class SqlDocumentNumberGenerator(OfficeSupplyDbContext db, TimeProvider clock) : IDocumentNumberGenerator
{
    public async Task<string> GenerateAsync(DocumentType documentType, DateOnly period, Guid? actorId,
        CancellationToken cancellationToken)
    {
        var sequence = await AllocateSequenceAsync(DocumentNumber.Prefix(documentType), DocumentNumber.PeriodKey(period),
            actorId, cancellationToken);
        return DocumentNumber.Format(documentType, period, sequence);
    }

    internal async Task<long> AllocateSequenceAsync(string prefix, string periodKey, Guid? actorId,
        CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Document numbering requires the caller's active database transaction.");
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandTimeout = db.Database.GetCommandTimeout() ?? command.CommandTimeout;
        command.Parameters.Add(new SqlParameter("@documentType", SqlDbType.NVarChar, 50) { Value = prefix });
        command.Parameters.Add(new SqlParameter("@period", SqlDbType.Char, 6) { Value = periodKey });
        command.Parameters.Add(new SqlParameter("@now", SqlDbType.DateTimeOffset) { Value = clock.GetUtcNow().ToUniversalTime() });
        command.Parameters.Add(new SqlParameter("@actor", SqlDbType.UniqueIdentifier) { Value = actorId is { } id ? id : DBNull.Value });

        // Protect the row or its missing key range until the owning transaction completes.
        command.CommandText = """
            DECLARE @lastNumber bigint;
            SELECT @lastNumber = [LastNumber]
            FROM [system].[DocumentCounters] WITH (UPDLOCK, HOLDLOCK, ROWLOCK, INDEX(PK_DocumentCounters))
            WHERE [DocumentType] = @documentType AND [Period] = @period;

            IF @lastNumber IS NULL
                INSERT INTO [system].[DocumentCounters] ([DocumentType], [Period], [LastNumber], [CreatedAt], [CreatedBy])
                OUTPUT inserted.[LastNumber]
                VALUES (@documentType, @period, 1, @now, @actor);
            ELSE IF @lastNumber < 9223372036854775807
                UPDATE [system].[DocumentCounters]
                SET [LastNumber] = @lastNumber + 1, [UpdatedAt] = @now, [UpdatedBy] = @actor
                OUTPUT inserted.[LastNumber]
                WHERE [DocumentType] = @documentType AND [Period] = @period;
            """;

        return await command.ExecuteScalarAsync(cancellationToken) is long sequence
            ? sequence
            : throw new OverflowException("The document numbering sequence for this type and period is exhausted.");
    }
}
