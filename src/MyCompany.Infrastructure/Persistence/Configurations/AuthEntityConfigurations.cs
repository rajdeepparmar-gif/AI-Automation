using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(u => u.Id);

        builder.Property(u => u.Username).HasMaxLength(50).IsRequired();
        builder.Property(u => u.NormalizedUsername).HasMaxLength(50).IsRequired();
        builder.Property(u => u.Email).HasMaxLength(254).IsRequired();
        builder.Property(u => u.NormalizedEmail).HasMaxLength(254).IsRequired();
        builder.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired();
        builder.Property(u => u.SecurityVersion).HasDefaultValue(1).IsRequired();
        builder.Property(u => u.IsActive).HasDefaultValue(true).IsRequired();
        builder.Property(u => u.IsDeleted).HasDefaultValue(false).IsRequired();
        builder.Property(u => u.FailedLoginCount).HasDefaultValue(0).IsRequired();
        builder.Property(u => u.RowVersion).IsRowVersion();

        builder.HasIndex(u => u.NormalizedUsername)
            .IsUnique()
            .HasDatabaseName("IX_Users_NormalizedUsername");

        builder.HasIndex(u => u.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("IX_Users_NormalizedEmail");
    }
}

internal sealed class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
{
    public void Configure(EntityTypeBuilder<AuthSession> builder)
    {
        builder.ToTable("AuthSessions");
        builder.HasKey(s => s.Id);

        builder.Property(s => s.RevocationReason).HasMaxLength(100);

        builder.HasOne(s => s.User)
            .WithMany(u => u.Sessions)
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => new { s.UserId, s.RevokedAtUtc })
            .HasDatabaseName("IX_AuthSessions_UserId_RevokedAtUtc");
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();

        builder.HasOne(t => t.Session)
            .WithMany(s => s.RefreshTokens)
            .HasForeignKey(t => t.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(t => t.TokenHash)
            .IsUnique()
            .HasDatabaseName("IX_RefreshTokens_TokenHash");

        builder.HasIndex(t => new { t.SessionId, t.RevokedAtUtc })
            .HasDatabaseName("IX_RefreshTokens_SessionId_RevokedAtUtc");
    }
}

internal sealed class AuthAuditLogConfiguration : IEntityTypeConfiguration<AuthAuditLog>
{
    public void Configure(EntityTypeBuilder<AuthAuditLog> builder)
    {
        builder.ToTable("AuthAuditLogs");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.EventType)
            .HasConversion<string>()
            .HasMaxLength(64)
            .IsRequired();
        builder.Property(a => a.Outcome).HasMaxLength(32).IsRequired();
        builder.Property(a => a.CorrelationId).HasMaxLength(100);
        builder.Property(a => a.ClientIpHash).HasMaxLength(128);
        builder.Property(a => a.Detail).HasMaxLength(256);

        builder.HasIndex(a => a.OccurredAtUtc)
            .HasDatabaseName("IX_AuthAuditLogs_OccurredAtUtc");
        builder.HasIndex(a => a.UserId)
            .HasDatabaseName("IX_AuthAuditLogs_UserId");
    }
}
