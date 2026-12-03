namespace OfficeSupply.Application.Features.Administration;

public interface IAdministrationPasswordFingerprint
{
    byte[] Protect(string password);
    bool Matches(byte[] protectedFingerprint, string password);
}
