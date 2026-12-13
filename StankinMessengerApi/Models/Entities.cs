using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace StankinMessengerApi.Models;

/// <summary>Роли пользователей системы.</summary>
public static class Roles
{
    public const string Admin = "admin";
    public const string Teacher = "teacher";
    public const string Student = "student";

    public static readonly string[] All = { Admin, Teacher, Student };

    public static bool IsStaff(string? role) => role is Admin or Teacher;
}

[Table("users")]
public class User
{
    [Key, Column("id_user")] public int IdUser { get; set; }

    /// <summary>Для студента — номер студенческого билета, для сотрудника — текстовый логин.</summary>
    [Column("login")] public string Login { get; set; } = string.Empty;

    /// <summary>Хэш пароля в формате PBKDF2 (см. PasswordHasher).</summary>
    [Column("password_hash")] public string PasswordHash { get; set; } = string.Empty;

    [Column("full_name")] public string? FullName { get; set; }
    [Column("study_group")] public string? StudyGroup { get; set; }
    [Column("role")] public string Role { get; set; } = Roles.Student;

    [NotMapped] public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Login : FullName!;
}

[Table("group_chat")]
public class GroupChat
{
    [Key, Column("id_chat")] public int IdChat { get; set; }
    [Column("title")] public string Title { get; set; } = string.Empty;
    [Column("id_owner")] public int IdOwner { get; set; }
    [Column("rules")] public string? Rules { get; set; }

    /// <summary>false — режим «Только для чтения»: студенты не могут писать.</summary>
    [Column("is_open")] public bool IsOpen { get; set; } = true;

    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

[Table("chat_members")]
public class ChatMember
{
    [Column("id_user")] public int IdUser { get; set; }
    [Column("id_chat")] public int IdChat { get; set; }
}

/// <summary>Типы сообщений.</summary>
public static class MessageTypes
{
    public const string Text = "text";
    public const string Image = "image";
    public const string Video = "video";
    public const string File = "file";
    public const string Voice = "voice";
    public const string Call = "call";

    public static bool HasFile(string type) => type is Image or Video or File or Voice;
}

[Table("message")]
public class Message
{
    [Key, Column("id_message")] public int IdMessage { get; set; }
    [Column("id_chat")] public int IdChat { get; set; }
    [Column("id_user")] public int IdUser { get; set; }
    [Column("dispatch_time")] public DateTime DispatchTime { get; set; } = DateTime.UtcNow;
    [Column("info")] public string Info { get; set; } = string.Empty;

    [Column("msg_type")] public string MsgType { get; set; } = MessageTypes.Text;
    [Column("file_name")] public string? FileName { get; set; }
    [Column("file_path")] public string? FilePath { get; set; }
    [Column("file_size")] public long? FileSize { get; set; }
    [Column("mime_type")] public string? MimeType { get; set; }
    [Column("edited_at")] public DateTime? EditedAt { get; set; }

    [ForeignKey(nameof(IdUser))] public User? Author { get; set; }
}

[Table("message_reads")]
public class MessageRead
{
    [Column("id_message")] public int IdMessage { get; set; }
    [Column("id_user")] public int IdUser { get; set; }
    [Column("read_at")] public DateTime ReadAt { get; set; } = DateTime.UtcNow;

    [ForeignKey(nameof(IdUser))] public User? User { get; set; }
}

[Table("message_reactions")]
public class MessageReaction
{
    [Column("id_message")] public int IdMessage { get; set; }
    [Column("id_user")] public int IdUser { get; set; }
    [Column("emoji")] public string Emoji { get; set; } = string.Empty;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [ForeignKey(nameof(IdUser))] public User? User { get; set; }
}

[Table("admin_activity")]
public class AdminActivity
{
    [Key, Column("id_activity")] public int IdActivity { get; set; }
    [Column("id_actor")] public int? IdActor { get; set; }
    [Column("action_type")] public string ActionType { get; set; } = "edit";
    [Column("title")] public string Title { get; set; } = string.Empty;
    [Column("subtitle")] public string? Subtitle { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
