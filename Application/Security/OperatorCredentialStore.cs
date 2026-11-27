using Microsoft.Extensions.Options;

namespace MonitoraUFF_API.Application.Security;

/// <summary>Valida as credenciais dos operadores contra a configuração.</summary>
public class OperatorCredentialStore
{
    // Hash de uma senha qualquer, usado para que um usuário inexistente custe o mesmo tempo.
    private static readonly string DummyHash = PasswordHasher.Hash(Guid.NewGuid().ToString());

    private readonly IOptionsMonitor<AuthOptions> _options;

    public OperatorCredentialStore(IOptionsMonitor<AuthOptions> options)
    {
        _options = options;
    }

    public bool Validate(string userName, string password)
    {
        var user = Find(userName);
        var valid = PasswordHasher.Verify(password, user?.PasswordHash ?? DummyHash);
        return user is not null && valid;
    }

    public bool Exists(string userName) => Find(userName) is not null;

    private AuthUser? Find(string userName) =>
        _options.CurrentValue.Users.FirstOrDefault(u =>
            string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase));
}
