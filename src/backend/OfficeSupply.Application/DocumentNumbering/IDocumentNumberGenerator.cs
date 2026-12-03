namespace OfficeSupply.Application.DocumentNumbering;

public interface IDocumentNumberGenerator
{
    Task<string> GenerateAsync(DocumentType documentType, DateOnly period, Guid? actorId,
        CancellationToken cancellationToken);
}
