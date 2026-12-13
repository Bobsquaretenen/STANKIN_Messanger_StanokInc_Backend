using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Models;

namespace StankinMessengerApi.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<GroupChat> GroupChats => Set<GroupChat>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ChatMember> ChatMembers => Set<ChatMember>();
    public DbSet<MessageRead> MessageReads => Set<MessageRead>();
    public DbSet<MessageReaction> MessageReactions => Set<MessageReaction>();
    public DbSet<AdminActivity> AdminActivities => Set<AdminActivity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ChatMember>().HasKey(cm => new { cm.IdUser, cm.IdChat });
        modelBuilder.Entity<MessageRead>().HasKey(r => new { r.IdMessage, r.IdUser });
        modelBuilder.Entity<MessageReaction>().HasKey(r => new { r.IdMessage, r.IdUser, r.Emoji });

        modelBuilder.Entity<User>().HasIndex(u => u.Login).IsUnique();
    }
}
