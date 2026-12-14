namespace Spiderly.Shared.Helpers
{
    /// <summary>
    /// Finds a local PostgreSQL the CLI can reach (each known host and port, each known login) and gives its connection string.
    /// </summary>
    public static class PostgreSQLConnectionProbe
    {
        public static string? CreatePostgreSQLConnectionString(string databaseName)
        {
            List<(string password, bool useIntegratedSecurity)> authMethods = new List<(string, bool)>
            {
                ("", true),
                ("", false),
                ("postgres", false),
                ("password", false),
                ("admin", false)
            };

            return TryPostgreSQLConnection(databaseName, authMethods);
        }

        public static string? CreatePostgreSQLConnectionString(string databaseName, string customPassword)
        {
            List<(string password, bool useIntegratedSecurity)> authMethods = new List<(string, bool)>
            {
                (customPassword, false)
            };

            return TryPostgreSQLConnection(databaseName, authMethods);
        }

        private static string? TryPostgreSQLConnection(string databaseName, List<(string password, bool useIntegratedSecurity)> authMethods)
        {
            List<(string host, int port)> dataSources = new List<(string, int)>
            {
                ("localhost", 54320),
                ("localhost", 5432),
                ("127.0.0.1", 5432)
            };

            foreach ((string host, int port) in dataSources)
            {
                foreach ((string password, bool useIntegratedSecurity) in authMethods)
                {
                    string authType = useIntegratedSecurity ? "Integrated Security" : (string.IsNullOrEmpty(password) ? "no password" : "password auth");
                    Console.WriteLine($"  Trying PostgreSQL at {host}:{port} with {authType}...");
                    string connectionString = BuildPostgresConnectionString(host, port, "postgres", password, useIntegratedSecurity);
                    if (TryConnectPostgres(connectionString))
                    {
                        return BuildPostgresConnectionString(host, port, databaseName, password, useIntegratedSecurity);
                    }
                }
            }

            return null;
        }

        private static string BuildPostgresConnectionString(string host, int port, string database, string password, bool useIntegratedSecurity)
        {
            if (useIntegratedSecurity && string.IsNullOrEmpty(password))
            {
                return $"Host={host};Port={port};Database={database};Username=postgres;Integrated Security=true;";
            }
            if (string.IsNullOrEmpty(password))
            {
                return $"Host={host};Port={port};Database={database};Username=postgres;";
            }
            return $"Host={host};Port={port};Database={database};Username=postgres;Password={password};";
        }

        private static bool TryConnectPostgres(string connectionString)
        {
            try
            {
                string connectionStringWithTimeout = connectionString + "Timeout=3;";
                using (Npgsql.NpgsqlConnection connection = new Npgsql.NpgsqlConnection(connectionStringWithTimeout))
                {
                    connection.Open();
                    return true;
                }
            }
            catch { }

            return false;
        }
    }
}
