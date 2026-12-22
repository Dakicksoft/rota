// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using Rota.Domain.Enums;
using Rota.Domain.Identities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Rota.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder
            .ToTable("users", schema: "identity");
        builder.Property(e => e.Id)
            .HasDefaultValueSql("uuidv7()");

        // Each User can have many UserLogins
        builder.Property(x => x.Provider).HasMaxLength(50);
        builder.Property(x => x.AvatarUrl).HasMaxLength(255);
        builder.Property(x => x.RefreshToken).HasMaxLength(255);
        builder.Property(x => x.TimeZoneId).HasMaxLength(255);
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(50);
        builder.Property(x => x.PhoneNumber).HasMaxLength(15);
        builder.Property(x => x.LLMModelName).HasMaxLength(50);
        builder.Property(x => x.LlmApiKey).HasMaxLength(255);
        builder.Property(x => x.FirstName).HasMaxLength(255);
        builder.Property(x => x.LastName).HasMaxLength(255);
        // Varsayılan false: mevcut hesaplar geçici parolayla açılmadı, migration sonrası
        // hepsinin parola değiştirme ekranında kilitlenmesi olurdu.
        builder.Property(x => x.MustChangePassword).HasDefaultValue(false);
        builder.Property(e => e.LLMProvider).HasConversion(
                v => v.ToString(),
                v => (LLMProvider)Enum.Parse(typeof(LLMProvider), v))
            .HasMaxLength(20);
    }
}

public class ApplicationRoleConfiguration : IEntityTypeConfiguration<ApplicationRole>
{
    public void Configure(EntityTypeBuilder<ApplicationRole> builder)
    {
        builder
            .ToTable("roles", schema: "identity");

        builder.Property(e => e.DisplayName).HasMaxLength(128);
        builder.Property(e => e.Description).HasMaxLength(256);
        builder.Property(e => e.IsSystem).HasDefaultValue(false);
    }
}

public class ApplicationRoleClaimConfiguration : IEntityTypeConfiguration<ApplicationRoleClaim>
{
    public void Configure(EntityTypeBuilder<ApplicationRoleClaim> builder)
    {
        builder
            .ToTable("role_claims", schema: "identity");

        builder.HasOne(d => d.Role)
            .WithMany(p => p.RoleClaims)
            .HasForeignKey(d => d.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ApplicationUserRoleConfiguration : IEntityTypeConfiguration<ApplicationUserRole>
{
    public void Configure(EntityTypeBuilder<ApplicationUserRole> builder)
    {
        builder
            .ToTable("user_roles", schema: "identity");

        builder.HasOne(d => d.Role)
            .WithMany(p => p.UserRoles)
            .HasForeignKey(d => d.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(d => d.User)
            .WithMany(p => p.UserRoles)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ApplicationUserClaimConfiguration : IEntityTypeConfiguration<ApplicationUserClaim>
{
    public void Configure(EntityTypeBuilder<ApplicationUserClaim> builder)
    {
        builder
            .ToTable("user_claims", schema: "identity");

        builder.HasOne(d => d.User)
            .WithMany(p => p.UserClaims)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ApplicationUserLoginConfiguration : IEntityTypeConfiguration<ApplicationUserLogin>
{
    public void Configure(EntityTypeBuilder<ApplicationUserLogin> builder)
    {
        builder
            .ToTable("user_logins", schema: "identity");

        builder.HasOne(d => d.User)
            .WithMany(p => p.Logins)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ApplicationUserTokenConfiguration : IEntityTypeConfiguration<ApplicationUserToken>
{
    public void Configure(EntityTypeBuilder<ApplicationUserToken> builder)
    {
        builder
            .ToTable("user_tokens", schema: "identity");

        builder.HasOne(d => d.User)
            .WithMany(p => p.Tokens)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ApplicationUserPasskeyConfiguration : IEntityTypeConfiguration<ApplicationUserPasskey>
{
    public void Configure(EntityTypeBuilder<ApplicationUserPasskey> builder)
    {
        builder.ToTable("user_passkeys", schema: "identity");

        builder.HasKey(e => new { e.UserId, e.CredentialId });

        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .HasConstraintName("fk_user_passkeys_user")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
