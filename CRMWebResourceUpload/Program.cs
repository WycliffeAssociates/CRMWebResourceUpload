using System.Text;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;

namespace CRMWebResourceUpload
{
    class Program
    {
        // The solutioncomponent componenttype value for a web resource
        const int WebResourceComponentType = 61;

        // Maximum number of names to put in a single "in" condition when looking up web resources
        const int NameBatchSize = 500;

        // Max length of webresource.displayname. The name column allows 256 so long paths need trimming for the display name
        const int DisplayNameMaxLength = 200;

        // This is essentially the contents of the web resource type option set. It is used to map file extensions to resource types
        readonly static Dictionary<string, int> webResourceType = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", 1 },
            { ".htm", 1 },
            { ".css", 2 },
            { ".js", 3 },
            { ".xml", 4 },
            { ".png", 5 },
            { ".jpg", 6 },
            { ".jpeg", 6 },
            { ".gif", 7 },
            { ".xap", 8 },
            { ".xsl", 9 },
            { ".xslt", 9 },
            { ".ico", 10 },
            { ".svg", 11 },
            { ".resx", 12 },
        };

        static int Main(string[] args)
        {
            return CommandLineOptions.Invoke(args, options =>
            {
                try
                {
                    return Run(options);
                }
                catch (Exception ex)
                {
                    // ServiceClient wraps the useful details (auth failures etc) in inner exceptions
                    for (Exception? e = ex; e != null; e = e.InnerException)
                    {
                        Console.Error.WriteLine($"Error: {e.Message}");
                    }
                    return 1;
                }
            });
        }

        static int Run(CommandLineOptions options)
        {
            string solutionName = options.SolutionName;
            string source = options.Source;

            Console.WriteLine("Connecting");
            using ServiceClient service = new ServiceClient(options.ConnectionString);

            if (!service.IsReady)
            {
                Console.Error.WriteLine("Error connecting");
                Console.Error.WriteLine(service.LastError);
                return 1;
            }

            EntityReference? solution = GetSolution(service, solutionName);
            if (solution == null)
            {
                Console.Error.WriteLine($"Solution {solutionName} not found");
                return 1;
            }

            // Get the two lists of files to compare
            Console.WriteLine("Getting all local web resources");
            List<string> localFiles = GetLocalFiles(source);
            Console.WriteLine("Getting all current web resources");
            Dictionary<string, Entity> currentResources = GetWebResourcesByName(service, localFiles);
            HashSet<Guid> solutionWebResourceIds = GetSolutionWebResourceIds(service, solution);

            // Includes newly created web resources as well as updated ones since both need publishing
            List<Guid> updatedWebResourceIdsToPublish = new List<Guid>();
            int failures = 0;

            // Loop through all of the local files
            foreach (var file in localFiles)
            {
                string extension = Path.GetExtension(file);
                if (!webResourceType.TryGetValue(extension, out int type))
                {
                    Console.WriteLine($"Skipping {file}: file extension {extension} isn't a valid web resource type");
                    continue;
                }

                try
                {
                    var currentFileContents = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(source, file)));

                    if (!currentResources.TryGetValue(file, out Entity? cr))
                    {
                        Console.WriteLine($"Creating: {file}");
                        Entity newResource = new Entity("webresource");
                        newResource["content"] = currentFileContents;
                        newResource["name"] = file;
                        // Keep the end of the path so the file name is still visible
                        newResource["displayname"] = file.Length > DisplayNameMaxLength ? file[^DisplayNameMaxLength..] : file;
                        newResource["webresourcetype"] = new OptionSetValue(type);

                        // Need to do this funky workaround so that I can get it in the right solution
                        CreateRequest create = new CreateRequest()
                        {
                            Target = newResource
                        };
                        create.Parameters.Add("SolutionUniqueName", solutionName);

                        var response = (CreateResponse)service.Execute(create);
                        updatedWebResourceIdsToPublish.Add(response.id);
                        continue;
                    }

                    // Web resource names are unique across the environment so it may already exist outside of this solution
                    if (!solutionWebResourceIds.Contains(cr.Id))
                    {
                        Console.WriteLine($"Adding {file} to solution {solutionName}");
                        service.Execute(new AddSolutionComponentRequest()
                        {
                            ComponentType = WebResourceComponentType,
                            ComponentId = cr.Id,
                            SolutionUniqueName = solutionName,
                        });
                    }

                    if (currentFileContents == cr.GetAttributeValue<string>("content"))
                    {
                        Console.WriteLine($"Skipping {file} contents are the same");
                    }
                    else
                    {
                        Console.WriteLine($"Updating {file}");
                        // Only send the content so we don't try to write back columns that can't be updated
                        Entity update = new Entity("webresource", cr.Id);
                        update["content"] = currentFileContents;
                        service.Update(update);
                        updatedWebResourceIdsToPublish.Add(cr.Id);
                    }
                }
                catch (Exception ex)
                {
                    // Keep going so the resources that did succeed still get published
                    Console.Error.WriteLine($"Failed to upload {file}: {ex.Message}");
                    failures++;
                }
            }

            if (updatedWebResourceIdsToPublish.Count > 0)
            {
                Console.WriteLine($"Publishing {updatedWebResourceIdsToPublish.Count} web resource(s)");

                // Build the publish request xml
                StringBuilder publishxml = new StringBuilder();
                publishxml.AppendLine("<importexportxml>");
                publishxml.AppendLine("<webresources>");
                foreach (var i in updatedWebResourceIdsToPublish)
                {
                    publishxml.AppendLine($"<webresource>{i}</webresource>");
                }
                publishxml.AppendLine("</webresources>");
                publishxml.AppendLine("</importexportxml>");

                // Execute the publish request
                PublishXmlRequest publishRequest = new PublishXmlRequest() { ParameterXml = publishxml.ToString() };
                service.Execute(publishRequest);
            }
            else
            {
                Console.WriteLine("Skipping publish because no resources have changed");
            }

            if (failures > 0)
            {
                Console.Error.WriteLine($"{failures} file(s) failed to upload");
                return 1;
            }

            Console.WriteLine("All done");
            return 0;
        }

        /// <summary>
        /// Get a reference to a solution
        /// </summary>
        /// <param name="service">An instance of the organization service</param>
        /// <param name="solutionName">The unique name of the solution to get</param>
        /// <returns>A reference to the solution or null if it doesn't exist</returns>
        static EntityReference? GetSolution(IOrganizationService service, string solutionName)
        {
            QueryExpression solutionQuery = new QueryExpression("solution");
            solutionQuery.Criteria.AddCondition("uniquename", ConditionOperator.Equal, solutionName);
            solutionQuery.ColumnSet = new ColumnSet("uniquename");

            EntityCollection solutionResult = service.RetrieveMultiple(solutionQuery);
            return solutionResult.Entities.FirstOrDefault()?.ToEntityReference();
        }

        /// <summary>
        /// Get all the existing web resources that match the given names regardless of which solution they are in
        /// </summary>
        /// <param name="service">An instance of the organization service</param>
        /// <param name="names">The web resource names to look for</param>
        /// <returns>The matching web resources keyed by name</returns>
        static Dictionary<string, Entity> GetWebResourcesByName(IOrganizationService service, List<string> names)
        {
            // Dataverse compares names case insensitively so do the same here
            Dictionary<string, Entity> output = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);
            foreach (var batch in names.Chunk(NameBatchSize))
            {
                QueryExpression webResourceQuery = new QueryExpression("webresource");
                webResourceQuery.ColumnSet = new ColumnSet("content", "name");
                webResourceQuery.Criteria.AddCondition("name", ConditionOperator.In, batch);

                foreach (var resource in RetrieveAll(service, webResourceQuery))
                {
                    output[resource.GetAttributeValue<string>("name")] = resource;
                }
            }
            return output;
        }

        /// <summary>
        /// Get the ids of all the web resources in a given solution
        /// </summary>
        /// <param name="service">An instance of the organization service</param>
        /// <param name="solution">A reference to the solution to query for</param>
        /// <returns></returns>
        static HashSet<Guid> GetSolutionWebResourceIds(IOrganizationService service, EntityReference solution)
        {
            QueryExpression componentQuery = new QueryExpression("solutioncomponent");
            componentQuery.ColumnSet = new ColumnSet("objectid");
            componentQuery.Criteria.AddCondition("solutionid", ConditionOperator.Equal, solution.Id);
            componentQuery.Criteria.AddCondition("componenttype", ConditionOperator.Equal, WebResourceComponentType);

            return RetrieveAll(service, componentQuery).Select(c => c.GetAttributeValue<Guid>("objectid")).ToHashSet();
        }

        /// <summary>
        /// Run a query and page through all of the results
        /// </summary>
        /// <param name="service">An instance of the organization service</param>
        /// <param name="query">The query to run</param>
        /// <returns></returns>
        static IEnumerable<Entity> RetrieveAll(IOrganizationService service, QueryExpression query)
        {
            query.PageInfo = new PagingInfo() { Count = 5000, PageNumber = 1 };
            while (true)
            {
                EntityCollection result = service.RetrieveMultiple(query);
                foreach (var entity in result.Entities)
                {
                    yield return entity;
                }
                if (!result.MoreRecords)
                {
                    yield break;
                }
                query.PageInfo.PageNumber++;
                query.PageInfo.PagingCookie = result.PagingCookie;
            }
        }

        /// <summary>
        /// Gets all of the files under a path, including subdirectories, as web resource names
        /// </summary>
        /// <param name="path">path to start at</param>
        /// <returns>Paths relative to <paramref name="path"/> using / as the separator</returns>
        static List<string> GetLocalFiles(string path)
        {
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(path, f).Replace(Path.DirectorySeparatorChar, '/'))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();
        }
    }
}
