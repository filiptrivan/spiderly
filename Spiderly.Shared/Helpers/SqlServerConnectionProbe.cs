using Microsoft.Data.SqlClient;

namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Finds a local SQL Server the CLI can reach (Docker first, then Windows Authentication) and gives its connection string.
    /// </summary>
    public static class SqlServerConnectionProbe
    {
        public static string? CreateSqlServerConnectionString(string databaseName)
        {
            string? dockerConnectionString = TryDockerSqlServerConnection(databaseName);
            if (dockerConnectionString != null)
                return dockerConnectionString;

            return TryWindowsAuthSqlServerConnection(databaseName);
        }

        private static string? TryDockerSqlServerConnection(string databaseName)
        {
            string dataSource = "localhost,14330";
            Console.WriteLine($"  Trying Docker SQL Server at {dataSource}...");
            SqlConnectionStringBuilder connectionStringBuilder = BuildDockerSqlConnectionString(dataSource, connectTimeout: 3);

            if (TrySqlServerConnection(connectionStringBuilder.ConnectionString))
            {
                connectionStringBuilder.InitialCatalog = databaseName;
                connectionStringBuilder.ConnectTimeout = 15;
                return connectionStringBuilder.ConnectionString;
            }

            return null;
        }

        private static string? TryWindowsAuthSqlServerConnection(string databaseName)
        {
            List<string> dataSources = new List<string>
            {
                "localhost",
                @"localhost\SQLEXPRESS",
                @"(localdb)\MSSQLLocalDB"
            };

            foreach (string dataSource in dataSources)
            {
                Console.WriteLine($"  Trying Windows Auth SQL Server at {dataSource}...");
                SqlConnectionStringBuilder connectionStringBuilder = BuildWindowsAuthSqlConnectionString(dataSource, connectTimeout: 3);

                if (TrySqlServerConnection(connectionStringBuilder.ConnectionString))
                {
                    connectionStringBuilder.InitialCatalog = databaseName;
                    connectionStringBuilder.ConnectTimeout = 15;
                    return connectionStringBuilder.ConnectionString;
                }
            }

            return null;
        }

        private static bool TrySqlServerConnection(string connectionString)
        {
            try
            {
                using SqlConnection connection = new SqlConnection(connectionString);
                connection.Open();
                return true;
            }
            catch { }

            return false;
        }

        private static SqlConnectionStringBuilder BuildDockerSqlConnectionString(string dataSource, int connectTimeout = 15)
        {
            return new SqlConnectionStringBuilder
            {
                DataSource = dataSource,
                InitialCatalog = "master",
                UserID = "sa",
                Password = "SqlServer123",
                Encrypt = false,
                MultipleActiveResultSets = true,
                ConnectTimeout = connectTimeout,
                TrustServerCertificate = true
            };
        }

        private static SqlConnectionStringBuilder BuildWindowsAuthSqlConnectionString(string dataSource, int connectTimeout = 15)
        {
            return new SqlConnectionStringBuilder
            {
                DataSource = dataSource,
                InitialCatalog = "master",
                IntegratedSecurity = true,
                Encrypt = false,
                MultipleActiveResultSets = true,
                ConnectTimeout = connectTimeout,
            };
        }
    }
}
