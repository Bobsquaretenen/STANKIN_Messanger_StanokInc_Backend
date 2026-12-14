namespace StankinMessengerApi.Models;

// ========== Аутентификация ==========
public record LoginDto(string Login, string Password, string? Role = null);

// ========== Чаты ==========
public record CreateChatDto(string Title, int? IdOwner = null, bool IsOpen = true, List<string>? GroupNames = null);
public record UpdateChatDto(string? Title = null, bool? IsOpen = null);
public record AddGroupsDto(List<string> GroupNames);
public record AddMemberDto(int IdUser);

// ========== Сообщения, прочтения и реакции ==========
public record SendMessageDto(int IdChat, int? IdUser, string Info);
public record EditMessageDto(string Info);
public record MarkReadDto(int? LastMessageId = null, List<int>? MessageIds = null);
public record ToggleReactionDto(string Emoji);

// ========== Звонки ==========
public record StartCallDto(string? Mode = "video");

// ========== Администрирование ==========
public record CreateUserDto(string Login, string? Password, string? FullName, string? StudyGroup, string Role);
public record UpdateUserDto(string? FullName, string? Login, string? StudyGroup, string? Password = null);
public record ChangePasswordDto(string NewPassword);
public record RenameGroupDto(string NewName);
public record BulkImportUsersDto(List<CreateUserDto> Users);
