using Microsoft.Data.Sqlite;
using MyForm.Helpers;

namespace MyForm.Data;

/// <summary>SQLite connection, schema initialization, and safe snapshot support for the application.</summary>
public static class SqliteDatabase
{
    public const int CurrentSchemaVersion = 2;
    private static string DefaultDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechHub");
    public static string DatabasePath => Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH") is { Length: > 0 } path ? Path.GetFullPath(path) : Path.Combine(DefaultDataDirectory, "techhub.db");
    public static string DataDirectory => Path.GetDirectoryName(DatabasePath) ?? DefaultDataDirectory;

    public static SqliteConnection OpenConnection()
    {
        Directory.CreateDirectory(DataDirectory);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 10,
            Pooling = false
        };
        var connection = new SqliteConnection(builder.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    /// <summary>Creates a consistent SQLite snapshot without modifying the source database.</summary>
    public static void CreateSnapshot(string sourcePath, string destinationPath)
    {
        string source = Path.GetFullPath(sourcePath);
        string destination = Path.GetFullPath(destinationPath);
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("A database snapshot must use a separate file.");
        if (!File.Exists(source)) throw new FileNotFoundException("The source database does not exist.", source);
        if (File.Exists(destination)) throw new IOException("The snapshot destination already exists; it was left unchanged.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var sourceBuilder = new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, ForeignKeys = true, Pooling = false };
        var destinationBuilder = new SqliteConnectionStringBuilder { DataSource = destination, Mode = SqliteOpenMode.ReadWriteCreate, ForeignKeys = true, Pooling = false };
        using var sourceConnection = new SqliteConnection(sourceBuilder.ToString());
        using var destinationConnection = new SqliteConnection(destinationBuilder.ToString());
        try
        {
            sourceConnection.Open();
            destinationConnection.Open();
            sourceConnection.BackupDatabase(destinationConnection);
        }
        catch
        {
            destinationConnection.Dispose();
            foreach (string file in new[] { destination, destination + "-wal", destination + "-shm" })
                try { if (File.Exists(file)) File.Delete(file); } catch { }
            throw;
        }
    }

    public static void Initialize()
    {
        Directory.CreateDirectory(DataDirectory);
        bool existed = File.Exists(DatabasePath);
        int before = existed ? ReadSchemaVersion() : 0;
        if (existed && before < CurrentSchemaVersion) CreatePreMigrationBackup();
        ApplySafeMigrations();
        SeedDefaults();
    }

    public static int ReadSchemaVersion()
    {
        if (!File.Exists(DatabasePath)) return 0;
        using var connection = OpenConnection();
        if (!TableExists(connection, "TechHubSchema")) return 0;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Version FROM TechHubSchema ORDER BY rowid DESC LIMIT 1;";
        return Convert.ToInt32(command.ExecuteScalar() ?? 0, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void ApplySafeMigrations()
    {
        using var connection = OpenConnection();
        int version = TableExists(connection, "TechHubSchema")
            ? ExecuteScalarInt(connection, null, "SELECT Version FROM TechHubSchema ORDER BY rowid DESC LIMIT 1;")
            : 0;
        using var transaction = connection.BeginTransaction();
        Execute(connection, transaction, "CREATE TABLE IF NOT EXISTS TechHubSchema (Version INTEGER NOT NULL);");
        EnsureCoreTables(connection, transaction);
        EnsureColumn(connection, transaction, "Users", "RegisteredAt", "TEXT NOT NULL DEFAULT '2000-01-01T00:00:00Z'");
        EnsureColumn(connection, transaction, "Users", "EmailVerified", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, transaction, "Categories", "ImagePath", "TEXT NULL");
        EnsureColumn(connection, transaction, "Products", "ImagePath", "TEXT NULL");
        EnsureColumn(connection, transaction, "Orders", "ConfirmedAt", "TEXT NULL");
        EnsureColumn(connection, transaction, "Messages", "SenderName", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Messages", "SenderEmail", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Messages", "Status", "TEXT NOT NULL DEFAULT 'New'");
        EnsureColumn(connection, transaction, "Messages", "ReadAt", "TEXT NULL");
        EnsureColumn(connection, transaction, "Messages", "RepliedAt", "TEXT NULL");
        EnsureColumn(connection, transaction, "Settings", "SenderName", "TEXT NOT NULL DEFAULT 'TechHub'");
        EnsureColumn(connection, transaction, "Settings", "SenderEmail", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Settings", "AdministratorEmail", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Settings", "EmailServiceUrl", "TEXT NOT NULL DEFAULT 'http://127.0.0.1:47831/email'");
        Execute(connection, transaction, "UPDATE Products SET ImagePath='' WHERE ImagePath IS NULL;");
        Execute(connection, transaction, "UPDATE Categories SET ImagePath='' WHERE ImagePath IS NULL;");
        Execute(connection, transaction, "UPDATE Banners SET ImagePath='' WHERE ImagePath IS NULL;");
        Execute(connection, transaction, "UPDATE Settings SET EmailServiceUrl='http://127.0.0.1:47831/email' WHERE EmailServiceUrl IS NULL OR trim(EmailServiceUrl)='';");
        Execute(connection, transaction, "CREATE INDEX IF NOT EXISTS IX_SecurityTokens_User_Purpose_Created ON SecurityTokens(UserId,Purpose,CreatedAt);");
        Execute(connection, transaction, "CREATE INDEX IF NOT EXISTS IX_Messages_Created_Status ON Messages(Created,Status);");
        Execute(connection, transaction, "CREATE INDEX IF NOT EXISTS IX_Users_Email_Lookup ON Users(Email COLLATE NOCASE);");
        EnsureNormalizedUniqueIndex(connection, transaction, "Users", "Email", "IX_Users_Email_Normalized");
        EnsureNormalizedUniqueIndex(connection, transaction, "Categories", "Name", "IX_Categories_Name_Normalized");
        EnsureNormalizedUniqueIndex(connection, transaction, "Orders", "Number", "IX_Orders_Number_Normalized");
        EnsureRelationshipTriggers(connection, transaction);
        if (version == 0) Execute(connection, transaction, $"INSERT INTO TechHubSchema(Version) VALUES({CurrentSchemaVersion});");
        else if (version < CurrentSchemaVersion) Execute(connection, transaction, $"UPDATE TechHubSchema SET Version={CurrentSchemaVersion};");
        transaction.Commit();
    }

    private static void CreatePreMigrationBackup()
    {
        string backup = Path.Combine(DataDirectory, $"techhub.pre-v{CurrentSchemaVersion}-{DateTime.Now:yyyyMMddHHmmssfff}.db");
        CreateSnapshot(DatabasePath, backup);
    }

    private static void EnsureCoreTables(SqliteConnection connection, SqliteTransaction transaction)
    {
        string[] statements =
        [
            "CREATE TABLE IF NOT EXISTS Roles (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL);",
            "CREATE TABLE IF NOT EXISTS Users (Id INTEGER PRIMARY KEY AUTOINCREMENT, FullName TEXT NOT NULL, Email TEXT NOT NULL, Phone TEXT NOT NULL DEFAULT '', PasswordHash TEXT NOT NULL, RoleId INTEGER NOT NULL DEFAULT 2 REFERENCES Roles(Id) ON DELETE RESTRICT, Active INTEGER NOT NULL DEFAULT 1, RegisteredAt TEXT NOT NULL DEFAULT '2000-01-01T00:00:00Z', EmailVerified INTEGER NOT NULL DEFAULT 0);",
            "CREATE TABLE IF NOT EXISTS Addresses (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE, Text TEXT NOT NULL);",
            "CREATE TABLE IF NOT EXISTS Categories (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, ImagePath TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS Products (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, CategoryId INTEGER NOT NULL REFERENCES Categories(Id) ON DELETE RESTRICT, Price TEXT NOT NULL, Stock INTEGER NOT NULL DEFAULT 0, Description TEXT NOT NULL DEFAULT '', Active INTEGER NOT NULL DEFAULT 1, ImagePath TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS Orders (Id INTEGER PRIMARY KEY AUTOINCREMENT, Number TEXT NOT NULL, UserId INTEGER NULL DEFAULT 0 REFERENCES Users(Id) ON DELETE SET NULL, Customer TEXT NOT NULL, Phone TEXT NOT NULL, Email TEXT NOT NULL, Created TEXT NOT NULL, Shipping TEXT NOT NULL, Total TEXT NOT NULL, Status TEXT NOT NULL, Payment TEXT NOT NULL, Address TEXT NOT NULL, ConfirmedAt TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS OrderItems (Id INTEGER PRIMARY KEY AUTOINCREMENT, OrderId INTEGER NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE, ProductId INTEGER NULL DEFAULT 0, Name TEXT NOT NULL, Quantity INTEGER NOT NULL, UnitPrice TEXT NOT NULL);",
            "CREATE TABLE IF NOT EXISTS Settings (Id INTEGER PRIMARY KEY AUTOINCREMENT, ShippingFee TEXT NOT NULL DEFAULT '100', FreeShippingOver TEXT NOT NULL DEFAULT '2000', LowStockThreshold INTEGER NOT NULL DEFAULT 5, SenderName TEXT NOT NULL DEFAULT 'TechHub', SenderEmail TEXT NOT NULL DEFAULT '', AdministratorEmail TEXT NOT NULL DEFAULT '', EmailServiceUrl TEXT NOT NULL DEFAULT 'http://127.0.0.1:47831/email');",
            "CREATE TABLE IF NOT EXISTS Messages (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL DEFAULT 0, Created TEXT NOT NULL, Subject TEXT NOT NULL, Body TEXT NOT NULL, SenderName TEXT NOT NULL DEFAULT '', SenderEmail TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'New', ReadAt TEXT NULL, RepliedAt TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS SecurityTokens (Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE, Purpose TEXT NOT NULL, TokenHash TEXT NOT NULL, ExpiresAt TEXT NOT NULL, CreatedAt TEXT NOT NULL, UsedAt TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS EmailDeliveries (Id INTEGER PRIMARY KEY AUTOINCREMENT, \"Key\" TEXT NOT NULL, Type TEXT NOT NULL, RecipientHash TEXT NOT NULL, Status TEXT NOT NULL DEFAULT 'Pending', CreatedAt TEXT NOT NULL, SentAt TEXT NULL);",
            "CREATE TABLE IF NOT EXISTS Audit (Id INTEGER PRIMARY KEY AUTOINCREMENT, ActorUserId INTEGER NOT NULL, Action TEXT NOT NULL, TargetType TEXT NOT NULL, TargetId INTEGER NOT NULL, CreatedAt TEXT NOT NULL);",
            "CREATE TABLE IF NOT EXISTS Banners (Id INTEGER PRIMARY KEY AUTOINCREMENT, Title TEXT NOT NULL, Subtitle TEXT NOT NULL, ImagePath TEXT NULL, Active INTEGER NOT NULL DEFAULT 1);"
        ];
        foreach (string statement in statements) Execute(connection, transaction, statement);
    }

    private static void SeedDefaults()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (string role in new[] { "Admin", "Customer" })
        {
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO Roles(Name) SELECT $name WHERE NOT EXISTS(SELECT 1 FROM Roles WHERE lower(Name)=lower($name));";
            command.Parameters.AddWithValue("$name", role); command.ExecuteNonQuery();
        }
        if (ExecuteScalarInt(connection, transaction, "SELECT COUNT(*) FROM Settings;") == 0)
            Execute(connection, transaction, "INSERT INTO Settings(ShippingFee,FreeShippingOver,LowStockThreshold,SenderName,SenderEmail,AdministratorEmail,EmailServiceUrl) VALUES('100','2000',5,'TechHub','','','http://127.0.0.1:47831/email');");
        if (ExecuteScalarInt(connection, transaction, "SELECT COUNT(*) FROM Categories;") == 0)
        {
            foreach (string category in new[] { "Phones", "Computers", "Accessories", "Audio" })
            {
                using var command = connection.CreateCommand(); command.Transaction = transaction;
                command.CommandText = "INSERT INTO Categories(Name,ImagePath) VALUES($name,'');";
                command.Parameters.AddWithValue("$name", category); command.ExecuteNonQuery();
            }
        }
        if (ExecuteScalarInt(connection, transaction, "SELECT COUNT(*) FROM Products;") == 0)
        {
            SeedProduct(connection, transaction, "TechHub Wireless Headphones", "Audio", 1299m, 18, "Comfortable wireless sound for work and travel.");
            SeedProduct(connection, transaction, "TechHub USB-C Hub", "Accessories", 749m, 24, "Compact multiport hub for everyday setups.");
            SeedProduct(connection, transaction, "TechHub 65W Charger", "Accessories", 599m, 30, "Fast USB-C charging in a travel-ready design.");
            SeedProduct(connection, transaction, "TechHub Bluetooth Speaker", "Audio", 1599m, 12, "Portable speaker with room-filling audio.");
        }
        transaction.Commit();
    }

    private static void SeedProduct(SqliteConnection connection, SqliteTransaction transaction, string name, string category, decimal price, int stock, string description)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO Products(Name,CategoryId,Price,Stock,Description,Active,ImagePath) SELECT $name,Id,$price,$stock,$description,1,'' FROM Categories WHERE Name=$category COLLATE NOCASE LIMIT 1;";
        command.Parameters.AddWithValue("$name", name); command.Parameters.AddWithValue("$category", category);
        command.Parameters.AddWithValue("$price", price); command.Parameters.AddWithValue("$stock", stock); command.Parameters.AddWithValue("$description", description);
        command.ExecuteNonQuery();
    }

    private static void EnsureNormalizedUniqueIndex(SqliteConnection connection, SqliteTransaction transaction, string table, string column, string index)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM \"{table}\" GROUP BY lower(trim(\"{column}\")) HAVING COUNT(*)>1 LIMIT 1;";
        if (command.ExecuteScalar() is not null)
        {
            AppLog.Write(new InvalidDataException(), $"Duplicate normalized values in {table}.{column}; unique index withheld to preserve records");
            return;
        }
        Execute(connection, transaction, $"CREATE UNIQUE INDEX IF NOT EXISTS \"{index}\" ON \"{table}\"(lower(trim(\"{column}\"))); ");
    }

    private static void EnsureRelationshipTriggers(SqliteConnection connection, SqliteTransaction transaction)
    {
        string[] statements =
        [
            "CREATE TRIGGER IF NOT EXISTS TR_Users_Email_Insert BEFORE INSERT ON Users WHEN EXISTS(SELECT 1 FROM Users WHERE lower(trim(Email))=lower(trim(NEW.Email))) BEGIN SELECT RAISE(ABORT,'Users.Email must be unique without regard to case'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Users_Email_Update BEFORE UPDATE OF Email ON Users WHEN EXISTS(SELECT 1 FROM Users WHERE Id<>NEW.Id AND lower(trim(Email))=lower(trim(NEW.Email))) BEGIN SELECT RAISE(ABORT,'Users.Email must be unique without regard to case'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Orders_Number_Insert BEFORE INSERT ON Orders WHEN EXISTS(SELECT 1 FROM Orders WHERE lower(trim(Number))=lower(trim(NEW.Number))) BEGIN SELECT RAISE(ABORT,'Orders.Number must be unique'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Orders_Number_Update BEFORE UPDATE OF Number ON Orders WHEN EXISTS(SELECT 1 FROM Orders WHERE Id<>NEW.Id AND lower(trim(Number))=lower(trim(NEW.Number))) BEGIN SELECT RAISE(ABORT,'Orders.Number must be unique'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Users_Role_Insert BEFORE INSERT ON Users WHEN NOT EXISTS(SELECT 1 FROM Roles WHERE Id=NEW.RoleId) BEGIN SELECT RAISE(ABORT,'Users.RoleId does not reference Roles'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Users_Role_Update BEFORE UPDATE OF RoleId ON Users WHEN NOT EXISTS(SELECT 1 FROM Roles WHERE Id=NEW.RoleId) BEGIN SELECT RAISE(ABORT,'Users.RoleId does not reference Roles'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Roles_Delete_Restrict BEFORE DELETE ON Roles WHEN EXISTS(SELECT 1 FROM Users WHERE RoleId=OLD.Id) BEGIN SELECT RAISE(ABORT,'Roles row is still referenced by Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Addresses_User_Insert BEFORE INSERT ON Addresses WHEN NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'Addresses.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Addresses_User_Update BEFORE UPDATE OF UserId ON Addresses WHEN NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'Addresses.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Products_Category_Insert BEFORE INSERT ON Products WHEN NOT EXISTS(SELECT 1 FROM Categories WHERE Id=NEW.CategoryId) BEGIN SELECT RAISE(ABORT,'Products.CategoryId does not reference Categories'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Products_Category_Update BEFORE UPDATE OF CategoryId ON Products WHEN NOT EXISTS(SELECT 1 FROM Categories WHERE Id=NEW.CategoryId) BEGIN SELECT RAISE(ABORT,'Products.CategoryId does not reference Categories'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Categories_Name_Insert BEFORE INSERT ON Categories WHEN EXISTS(SELECT 1 FROM Categories WHERE lower(trim(Name))=lower(trim(NEW.Name))) BEGIN SELECT RAISE(ABORT,'Categories.Name must be unique without regard to case'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Categories_Name_Update BEFORE UPDATE OF Name ON Categories WHEN EXISTS(SELECT 1 FROM Categories WHERE Id<>NEW.Id AND lower(trim(Name))=lower(trim(NEW.Name))) BEGIN SELECT RAISE(ABORT,'Categories.Name must be unique without regard to case'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Categories_Delete_Restrict BEFORE DELETE ON Categories WHEN EXISTS(SELECT 1 FROM Products WHERE CategoryId=OLD.Id) BEGIN SELECT RAISE(ABORT,'Categories row is still referenced by Products'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Products_Amounts_Insert BEFORE INSERT ON Products WHEN CAST(NEW.Price AS REAL)<0 OR NEW.Stock<0 BEGIN SELECT RAISE(ABORT,'Product price and stock must be non-negative'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Products_Amounts_Update BEFORE UPDATE OF Price,Stock ON Products WHEN CAST(NEW.Price AS REAL)<0 OR NEW.Stock<0 BEGIN SELECT RAISE(ABORT,'Product price and stock must be non-negative'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Orders_User_Insert BEFORE INSERT ON Orders WHEN NEW.UserId IS NOT NULL AND NEW.UserId<>0 AND NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'Orders.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Orders_User_Update BEFORE UPDATE OF UserId ON Orders WHEN NEW.UserId IS NOT NULL AND NEW.UserId<>0 AND NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'Orders.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_OrderItems_Order_Insert BEFORE INSERT ON OrderItems WHEN NOT EXISTS(SELECT 1 FROM Orders WHERE Id=NEW.OrderId) BEGIN SELECT RAISE(ABORT,'OrderItems.OrderId does not reference Orders'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_OrderItems_Order_Update BEFORE UPDATE OF OrderId ON OrderItems WHEN NOT EXISTS(SELECT 1 FROM Orders WHERE Id=NEW.OrderId) BEGIN SELECT RAISE(ABORT,'OrderItems.OrderId does not reference Orders'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Orders_Delete_Cascade AFTER DELETE ON Orders BEGIN DELETE FROM OrderItems WHERE OrderId=OLD.Id; END;",
            "CREATE TRIGGER IF NOT EXISTS TR_SecurityTokens_User_Insert BEFORE INSERT ON SecurityTokens WHEN NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'SecurityTokens.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_SecurityTokens_User_Update BEFORE UPDATE OF UserId ON SecurityTokens WHEN NOT EXISTS(SELECT 1 FROM Users WHERE Id=NEW.UserId) BEGIN SELECT RAISE(ABORT,'SecurityTokens.UserId does not reference Users'); END;",
            "CREATE TRIGGER IF NOT EXISTS TR_Users_Delete_Children BEFORE DELETE ON Users BEGIN DELETE FROM Addresses WHERE UserId=OLD.Id; DELETE FROM SecurityTokens WHERE UserId=OLD.Id; UPDATE Orders SET UserId=0 WHERE UserId=OLD.Id; END;"
        ];
        foreach (string statement in statements) Execute(connection, transaction, statement);
    }

    private static bool TableExists(SqliteConnection connection, string table, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name LIMIT 1;";
        command.Parameters.AddWithValue("$name", table);
        return command.ExecuteScalar() is not null;
    }

    private static void EnsureColumn(SqliteConnection connection, SqliteTransaction transaction, string table, string column, string definition)
    {
        if (!TableExists(connection, table, transaction)) return;
        using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = $"PRAGMA table_info(\"{table}\");";
        using var reader = command.ExecuteReader();
        while (reader.Read()) if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase)) return;
        reader.Close(); Execute(connection, transaction, $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};");
    }

    private static int ExecuteScalarInt(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar() ?? 0, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql; command.ExecuteNonQuery();
    }
}
