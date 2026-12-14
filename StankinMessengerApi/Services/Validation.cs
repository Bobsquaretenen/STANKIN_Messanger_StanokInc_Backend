using System.Text.RegularExpressions;

namespace StankinMessengerApi.Services;

/// <summary>Правила валидации данных (совпадают с ограничениями БД и проверками на фронтенде).</summary>
public static partial class Validation
{
    public const int MaxMessageLength = 4000;
    public const int MaxChatTitleLength = 100;
    public const long MaxFileSize = 50L * 1024 * 1024; // 50 МБ

    [GeneratedRegex("^[A-Za-z0-9]{3,20}$")]
    private static partial Regex LoginRegex();

    [GeneratedRegex("^[А-Яа-яЁёA-Za-z][А-Яа-яЁёA-Za-z -]*$")]
    private static partial Regex FullNameRegex();

    [GeneratedRegex("^[А-ЯЁ]{3}-[0-9]{2}-[0-9]{2}$")]
    private static partial Regex StudyGroupRegex();

    public static string? CheckLogin(string? login, string role)
    {
        if (string.IsNullOrWhiteSpace(login))
            return role == Models.Roles.Student ? "Укажите номер студенческого билета." : "Укажите логин.";
        if (!LoginRegex().IsMatch(login))
            return role == Models.Roles.Student
                ? "Номер студенческого билета: 3–20 символов (цифры и латинские буквы)."
                : "Логин: 3–20 символов, только латиница и цифры.";
        return null;
    }

    public static string? CheckFullName(string? fullName, bool required = true)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return required ? "Укажите ФИО." : null;
        if (fullName.Length > 60) return "ФИО не должно превышать 60 символов.";
        if (!FullNameRegex().IsMatch(fullName)) return "ФИО может содержать только буквы, пробелы и дефисы.";
        return null;
    }

    public static string? CheckStudyGroup(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return "Укажите учебную группу.";
        if (!StudyGroupRegex().IsMatch(group)) return "Группа должна быть в формате ИДБ-24-18.";
        return null;
    }

    public static string? CheckPassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) return "Укажите пароль.";
        if (password.Length < 4) return "Пароль должен содержать минимум 4 символа.";
        if (password.Length > 100) return "Пароль слишком длинный.";
        if (password.Any(char.IsWhiteSpace)) return "Пароль не должен содержать пробелов.";
        return null;
    }

    public static string NormalizeGroup(string? group) =>
        (group ?? string.Empty).Trim().ToUpperInvariant();

    public static string NormalizeName(string? name) =>
        Regex.Replace((name ?? string.Empty).Trim(), @"\s+", " ");
}
