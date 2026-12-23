using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyCompany.Application.Abstractions;
using MyCompany.Application.Services;
using MyCompany.Infrastructure.Persistence;
using MyCompany.Infrastructure.Persistence.Repositories;
using MyCompany.Infrastructure.Security;

namespace MyCompany.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            IConfiguration config = sp.GetRequiredService<IConfiguration>();
            string connectionString = config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
            options.UseSqlServer(connectionString);
        });

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
        services.AddSingleton<ITokenService, TokenService>();

        services.AddScoped<IUserAuthRepository, UserAuthRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDevelopmentUserSeeder, DevelopmentUserSeeder>();

        return services;
    }
}
