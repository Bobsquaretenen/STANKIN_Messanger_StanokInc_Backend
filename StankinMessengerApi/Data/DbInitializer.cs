using Microsoft.EntityFrameworkCore;
using Npgsql;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Data;

/// <summary>
/// Подготовка базы данных при старте приложения:
/// 1) создаёт БД, если её нет;
/// 2) применяет идемпотентный скрипт схемы (Data/Sql/schema.sql);
/// 3) создаёт учётную запись администратора и (опционально) демо-данные.
/// </summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        var connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:DefaultConnection.");

        await EnsureDatabaseExistsAsync(connectionString, logger);
        await ApplySchemaAsync(connectionString, logger);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await SeedAdminAsync(db, config, logger);
        if (config.GetValue("Seed:DemoData", false))
            await SeedDemoDataAsync(db, logger);
    }

    private static async Task EnsureDatabaseExistsAsync(string connectionString, ILogger logger)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var dbName = builder.Database ?? "messenger";
            builder.Database = "postgres";

            logger.LogWarning("База данных {Db} не найдена — создаём её.", dbName);
            await using var conn = new NpgsqlConnection(builder.ConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                $"CREATE DATABASE \"{dbName.Replace("\"", "\"\"")}\" ENCODING 'UTF8' TEMPLATE template0", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task ApplySchemaAsync(string connectionString, ILogger logger)
    {
        var assembly = typeof(DbInitializer).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .First(n => n.EndsWith("schema.sql", StringComparison.OrdinalIgnoreCase));

        await using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync();

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand(sql, conn, tx))
        {
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        logger.LogInformation("Схема базы данных проверена и актуальна.");
    }

    private static async Task SeedAdminAsync(AppDbContext db, IConfiguration config, ILogger logger)
    {
        if (await db.Users.AnyAsync(u => u.Role == Roles.Admin)) return;

        var login = config["Seed:AdminLogin"] ?? "admin";
        var password = config["Seed:AdminPassword"] ?? "admin123";

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Login == login);
        if (existing != null)
        {
            logger.LogWarning("Логин {Login} занят пользователем с ролью {Role}; администратор не создан.", login, existing.Role);
            return;
        }

        db.Users.Add(new User
        {
            Login = login,
            PasswordHash = PasswordHasher.Hash(password),
            FullName = "Администратор",
            Role = Roles.Admin
        });
        await db.SaveChangesAsync();
        logger.LogWarning("Создан администратор по умолчанию: {Login} / {Password}. Смените пароль!", login, password);
    }

    private static async Task SeedDemoDataAsync(AppDbContext db, ILogger logger)
    {
        if (await db.Users.AnyAsync(u => u.Role != Roles.Admin)) return;

        var teacher = new User
        {
            Login = "teacher",
            PasswordHash = PasswordHasher.Hash("teacher123"),
            FullName = "Петров Пётр Петрович",
            Role = Roles.Teacher
        };
        db.Users.Add(teacher);

        var students = new List<User>();
        void AddStudent(string login, string name, string group) => students.Add(new User
        {
            Login = login,
            PasswordHash = PasswordHasher.Hash("student123"),
            FullName = name,
            StudyGroup = group,
            Role = Roles.Student
        });

        AddStudent("241801", "Иванов Иван Иванович", "ИДБ-24-18");
        AddStudent("241802", "Смирнова Анна Сергеевна", "ИДБ-24-18");
        AddStudent("241803", "Кузнецов Дмитрий Олегович", "ИДБ-24-18");
        AddStudent("241901", "Попова Мария Андреевна", "ИДБ-24-19");
        AddStudent("241902", "Соколов Артём Игоревич", "ИДБ-24-19");
        db.Users.AddRange(students);
        await db.SaveChangesAsync();

        var chat = new GroupChat { Title = "ИДБ-24-18 · Программирование", IdOwner = teacher.IdUser, IsOpen = true };
        db.GroupChats.Add(chat);
        await db.SaveChangesAsync();

        db.ChatMembers.Add(new ChatMember { IdChat = chat.IdChat, IdUser = teacher.IdUser });
        foreach (var s in students.Where(s => s.StudyGroup == "ИДБ-24-18"))
            db.ChatMembers.Add(new ChatMember { IdChat = chat.IdChat, IdUser = s.IdUser });

        db.Messages.Add(new Message
        {
            IdChat = chat.IdChat,
            IdUser = teacher.IdUser,
            Info = "Добрый день! Это учебный чат группы ИДБ-24-18. Здесь будут публиковаться материалы и объявления."
        });

        db.AdminActivities.Add(new AdminActivity
        {
            ActionType = "add",
            Title = "Инициализация базы данных",
            Subtitle = "Созданы группы ИДБ-24-18, ИДБ-24-19 и тестовые аккаунты",
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        logger.LogWarning("Созданы демо-данные: преподаватель teacher/teacher123, студенты 241801…241902 / student123.");
    }
}
