using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Models;

namespace StankinMessengerApi.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // Схема identity
    public DbSet<User> Users => Set<User>();

    // Схема chat
    public DbSet<GroupChat> GroupChats => Set<GroupChat>();
    public DbSet<ChatMember> ChatMembers => Set<ChatMember>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageAttachment> MessageAttachments => Set<MessageAttachment>();
    public DbSet<MessageRead> MessageReads => Set<MessageRead>();
    public DbSet<MessageReaction> MessageReactions => Set<MessageReaction>();

    // Схема storage
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<StoryEntry> Stories => Set<StoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChatMember>().HasKey(cm => new { cm.IdUser, cm.IdChat });
        modelBuilder.Entity<MessageAttachment>().HasKey(ma => new { ma.IdMessage, ma.IdFile });
        modelBuilder.Entity<MessageRead>().HasKey(r => new { r.IdMessage, r.IdUser });
        modelBuilder.Entity<MessageReaction>().HasKey(r => new { r.IdMessage, r.IdUser, r.Emoji });

        modelBuilder.Entity<User>().HasIndex(u => u.Login).IsUnique();
        modelBuilder.Entity<StoredFile>().HasIndex(f => f.FilePath).IsUnique();
    }
}
