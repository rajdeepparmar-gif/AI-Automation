namespace MyCompany.Application.Abstractions;

/// <summary>
/// Seeds a development-only user account from non-committed configuration when running in Development.
/// </summary>
public interface IDevelopmentUserSeeder
{
    Task<bool> SeedAsync(CancellationToken cancellationToken = default);
}
