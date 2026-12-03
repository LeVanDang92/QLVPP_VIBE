using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using OfficeSupply.Application.Features.Administration;

namespace OfficeSupply.Api.Security;

internal sealed class AdministrationPasswordFingerprint(IDataProtectionProvider provider) : IAdministrationPasswordFingerprint
{
    private readonly IDataProtector _protector = provider.CreateProtector("QLVPP.Administration.Idempotency.v1");

    public byte[] Protect(string password) => _protector.Protect(Fingerprint(password));

    public bool Matches(byte[] protectedFingerprint, string password) =>
        CryptographicOperations.FixedTimeEquals(_protector.Unprotect(protectedFingerprint), Fingerprint(password));

    private static byte[] Fingerprint(string password) => SHA256.HashData(Encoding.UTF8.GetBytes(password));
}
