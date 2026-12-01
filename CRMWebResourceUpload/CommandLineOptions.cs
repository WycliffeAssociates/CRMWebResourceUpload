using System.CommandLine;

namespace CRMWebResourceUpload
{
    /// <summary>
    /// The parsed command line options and the definition of the command that parses them
    /// </summary>
    class CommandLineOptions
    {
        // Environment variable that can hold the connection string so secrets don't have to be passed on the command line
        public const string ConnectionStringVariable = "DATAVERSE_CONNECTION_STRING";

        static readonly Option<string> connectionStringOption = new Option<string>("--connection-string", "-c")
        {
            Description = $"Dataverse connection string. Defaults to the {ConnectionStringVariable} environment variable so secrets don't have to be passed on the command line",
        };

        static readonly Option<string> solutionOption = new Option<string>("--solution", "-s")
        {
            Description = "Unique name of the solution to put the web resources in",
            Required = true,
        };

        static readonly Option<DirectoryInfo> sourceOption = new Option<DirectoryInfo>("--source", "-d")
        {
            Description = "Directory containing the web resources to upload",
            Required = true,
        }.AcceptExistingOnly();

        /// <summary>
        /// Dataverse connection string
        /// </summary>
        public required string ConnectionString { get; init; }

        /// <summary>
        /// Unique name of the solution to put the web resources in
        /// </summary>
        public required string SolutionName { get; init; }

        /// <summary>
        /// Full path of the directory containing the web resources to upload
        /// </summary>
        public required string Source { get; init; }

        /// <summary>
        /// Parse the command line and run the action with the parsed options
        /// </summary>
        /// <param name="args">The command line arguments</param>
        /// <param name="action">What to run with the parsed options. Returns the exit code</param>
        /// <returns>The exit code</returns>
        public static int Invoke(string[] args, Func<CommandLineOptions, int> action)
        {
            ParseResult parseResult = CreateRootCommand(action).Parse(args);

            // Before 2.0 the connection string was the first positional argument. Catch that here because the default
            // error output would echo the unmatched connection string, and the secret in it, into the build log
            if (parseResult.UnmatchedTokens.Any(LooksLikeConnectionString))
            {
                Console.Error.WriteLine("The connection string is no longer a positional argument.");
                Console.Error.WriteLine($"Pass it with --connection-string or set {ConnectionStringVariable}. Run with --help for usage.");
                return 1;
            }

            return parseResult.Invoke();
        }

        static RootCommand CreateRootCommand(Func<CommandLineOptions, int> action)
        {
            RootCommand rootCommand = new RootCommand("Uploads a directory of web resources to a Dataverse solution and publishes them")
            {
                connectionStringOption,
                solutionOption,
                sourceOption,
            };

            // The connection string can come from either place so it can't just be marked as required
            rootCommand.Validators.Add(result =>
            {
                if (string.IsNullOrWhiteSpace(GetConnectionString(result.GetValue(connectionStringOption))))
                {
                    result.AddError($"No connection string supplied. Pass --connection-string or set {ConnectionStringVariable}");
                }
            });

            rootCommand.SetAction(parseResult => action(new CommandLineOptions()
            {
                ConnectionString = GetConnectionString(parseResult.GetValue(connectionStringOption))!,
                SolutionName = parseResult.GetRequiredValue(solutionOption),
                Source = parseResult.GetRequiredValue(sourceOption).FullName,
            }));

            return rootCommand;
        }

        static string? GetConnectionString(string? fromOption)
        {
            return fromOption ?? Environment.GetEnvironmentVariable(ConnectionStringVariable);
        }

        static bool LooksLikeConnectionString(string token)
        {
            return token.Contains("AuthType=", StringComparison.OrdinalIgnoreCase)
                || token.Contains("Url=", StringComparison.OrdinalIgnoreCase);
        }
    }
}
