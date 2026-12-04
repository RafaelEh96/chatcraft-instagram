using ChatCraft.Domain.Models.Account;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ChatCraft.Infrastructure.Mapping;

public sealed class OAuthStateMap : IEntityTypeConfiguration<OAuthState>
{
    public void Configure(EntityTypeBuilder<OAuthState> b)
    {
        b.ToTable("oauth_states"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.StateHash).HasMaxLength(32).IsRequired(); b.HasIndex(x => x.StateHash).IsUnique();
        b.Property(x => x.SessionIdHash).HasMaxLength(64).IsRequired(); b.Property(x => x.ExpiresAtUtc).IsRequired();
        b.Property(x => x.ConsumedAtUtc).IsConcurrencyToken();
    }
}
