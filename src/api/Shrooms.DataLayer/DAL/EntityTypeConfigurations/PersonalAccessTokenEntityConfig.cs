using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.Contracts.Constants;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations
{
    internal class PersonalAccessTokenEntityConfig : IEntityTypeConfiguration<PersonalAccessToken>
    {
        public void Configure(EntityTypeBuilder<PersonalAccessToken> builder)
        {
            builder.ToTable("PersonalAccessTokens");

            builder.Property(x => x.UserId).IsRequired();
            builder.Property(x => x.Name).IsRequired().HasMaxLength(PersonalAccessTokenConstants.MaxNameLength);
            builder.Property(x => x.TokenHash)
                .IsRequired()
                .IsUnicode(false)
                .HasMaxLength(PersonalAccessToken.TokenHashLength)
                .IsFixedLength();
            builder.Property(x => x.Created).HasColumnType("datetime2");
            builder.Property(x => x.Modified).HasColumnType("datetime2");
            builder.Property(x => x.ExpiresAt).HasColumnType("datetime2");
            builder.Property(x => x.LastUsedAt).HasColumnType("datetime2");
            builder.Property(x => x.RevokedAt).HasColumnType("datetime2");

            // Every authenticated request looks the token up by its hash.
            builder.HasIndex(x => x.TokenHash)
                .IsUnique()
                .HasDatabaseName("IX_PersonalAccessTokens_TokenHash");

            builder.Property(x => x.ClientKey).IsUnicode(false).HasMaxLength(PersonalAccessToken.TokenHashLength).IsFixedLength();
            builder.Property(x => x.RefreshTokenHash).IsUnicode(false).HasMaxLength(PersonalAccessToken.TokenHashLength).IsFixedLength();
            builder.Property(x => x.PreviousRefreshTokenHash).IsUnicode(false).HasMaxLength(PersonalAccessToken.TokenHashLength).IsFixedLength();
            builder.Property(x => x.AuthorizationCodeId).IsUnicode(false).HasMaxLength(PersonalAccessToken.TokenHashLength).IsFixedLength();
            builder.Property(x => x.RefreshExpiresAt).HasColumnType("datetime2");

            // The token endpoint looks connections up by refresh token, and a code may be redeemed only once.
            builder.HasIndex(x => x.RefreshTokenHash)
                .IsUnique()
                .HasFilter("[RefreshTokenHash] IS NOT NULL")
                .HasDatabaseName("IX_PersonalAccessTokens_RefreshTokenHash");

            builder.HasIndex(x => x.PreviousRefreshTokenHash)
                .HasFilter("[PreviousRefreshTokenHash] IS NOT NULL")
                .HasDatabaseName("IX_PersonalAccessTokens_PreviousRefreshTokenHash");

            builder.HasIndex(x => x.AuthorizationCodeId)
                .IsUnique()
                .HasFilter("[AuthorizationCodeId] IS NOT NULL")
                .HasDatabaseName("IX_PersonalAccessTokens_AuthorizationCodeId");

            builder.HasIndex(x => x.UserId)
                .HasDatabaseName("IX_PersonalAccessTokens_UserId");

            builder.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Organization)
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
