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

/// <summary>Схема identity: таблица пользователей.</summary>
[Table("users", Schema = "identity")]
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

/// <summary>Схема chat: групповые чаты.</summary>
[Table("group_chat", Schema = "chat")]
public class GroupChat
{
    [Key, Column("id_chat")] public int IdChat { get; set; }
    [Column("title")] public string Title { get; set; } = string.Empty;
    [Column("id_owner")] public int IdOwner { get; set; }
    [Column("rules")] public string? Rules { get; set; }

    /// <summary>false — режим «Только для чтения»: студенты не могут писать.</summary>
    [Column("is_open")] public bool? IsOpenNullable { get; set; } = true;

    [NotMapped]
    public bool IsOpen
    {
        get => IsOpenNullable ?? true;
        set => IsOpenNullable = value;
    }
}

/// <summary>Схема chat: участники чатов.</summary>
[Table("chat_members", Schema = "chat")]
public class ChatMember
{
    [Column("id_user")] public int IdUser { get; set; }
    [Column("id_chat")] public int IdChat { get; set; }
}

/// <summary>Типы сообщений / вложений (соответствуют chk_attachment_type в БД).</summary>
public static class MessageTypes
{
    public const string Text = "text";
    public const string Image = "image";
    public const string Video = "video";
    public const string Audio = "audio";
    public const string Voice = "voice";
    public const string File = "file";
    public const string Call = "call";

    public static bool IsAttachment(string type) => type is Image or Video or Audio or Voice or File;
}

/// <summary>Схема chat: текстовые сообщения и привязка к вложениям.</summary>
[Table("message", Schema = "chat")]
public class Message
{
    [Key, Column("id_message")] public int IdMessage { get; set; }
    [Column("id_chat")] public int IdChat { get; set; }
    [Column("id_user")] public int IdUser { get; set; }
    [Column("dispatch_time")] public DateTime DispatchTime { get; set; } = DateTime.UtcNow;
    [Column("info")] public string Info { get; set; } = string.Empty;
    [Column("edited_at")] public DateTime? EditedAt { get; set; }

    [ForeignKey(nameof(IdUser))] public User? Author { get; set; }
}

/// <summary>Схема storage: метаданные загруженных файлов.</summary>
[Table("files", Schema = "storage")]
public class StoredFile
{
    [Key, Column("id_file")] public long IdFile { get; set; }
    [Column("id_user_uploader")] public int? IdUserUploader { get; set; }
    [Column("file_path")] public string FilePath { get; set; } = string.Empty;
    [Column("file_name")] public string FileName { get; set; } = string.Empty;
    [Column("mime_type")] public string MimeType { get; set; } = "application/octet-stream";
    [Column("file_size")] public long FileSize { get; set; }
    [Column("duration_sec")] public int? DurationSec { get; set; }

    [Column("created_at", TypeName = "timestamp without time zone")]
    public DateTime? CreatedAt { get; set; } = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
}

/// <summary>Схема chat: связь сообщений с файлами (LEFT JOIN по README_DB.md).</summary>
[Table("message_attachments", Schema = "chat")]
public class MessageAttachment
{
    [Column("id_message")] public int IdMessage { get; set; }
    [Column("id_file")] public long IdFile { get; set; }
    [Column("attachment_type")] public string AttachmentType { get; set; } = MessageTypes.File;

    [ForeignKey(nameof(IdFile))] public StoredFile? File { get; set; }
}

/// <summary>Схема chat: отметки о прочтении сообщений.</summary>
[Table("message_reads", Schema = "chat")]
public class MessageRead
{
    [Column("id_message")] public int IdMessage { get; set; }
    [Column("id_user")] public int IdUser { get; set; }

    [Column("read_at", TypeName = "timestamp without time zone")]
    public DateTime? ReadAt { get; set; } = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);

    [ForeignKey(nameof(IdUser))] public User? User { get; set; }
}

/// <summary>Схема chat: реакции на сообщения.</summary>
[Table("message_reactions", Schema = "chat")]
public class MessageReaction
{
    [Column("id_message")] public int IdMessage { get; set; }
    [Column("id_user")] public int IdUser { get; set; }
    [Column("emoji")] public string Emoji { get; set; } = string.Empty;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [ForeignKey(nameof(IdUser))] public User? User { get; set; }
}

/// <summary>Схема storage: журнал последних действий администратора (storage.story).</summary>
[Table("story", Schema = "storage")]
public class StoryEntry
{
    [Key, Column("id")] public int Id { get; set; }

    /// <summary>'Создание' | 'Изменение' | 'Удаление'</summary>
    [Column("action")] public string Action { get; set; } = "Изменение";

    /// <summary>Объект действия (например, 'Преподаватель: Петров П.П.' или 'Группа: ИДБ-24-18').</summary>
    [Column("subject")] public string? Subject { get; set; }

    [Column("completed")] public bool Completed { get; set; } = true;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
