[![Build](https://github.com/WycliffeAssociates/CRMWebResourceUpload/actions/workflows/pr-build.yml/badge.svg?branch=master)](https://github.com/WycliffeAssociates/CRMWebResourceUpload/actions/workflows/pr-build.yml)
# CRMWebResourceUpload
A utility to upload and create web resources in Dataverse (Dynamics 365 / Dynamics CRM)

# Description
Uploading multiple web resources to Dataverse is a bit of a hassle and gets even more difficult if you want to do so in 
a CD pipeline. So I wrote this piece of software to upload all of the resources in a folder (or set of folders) in order to integrate
with our internal build pipeline.

# Building
This is a .NET 10 console app that uses the [Dataverse ServiceClient](https://learn.microsoft.com/power-apps/developer/data-platform/xrm-tooling/use-connection-strings-xrm-tooling-connect)
(`Microsoft.PowerPlatform.Dataverse.Client`), so it builds and runs on Windows, Linux and macOS. You'll need the .NET 10 SDK.

`dotnet build CRMWebResourceUpload.sln -c Release`

To produce a standalone copy to drop into a pipeline:

`dotnet publish CRMWebResourceUpload/CRMWebResourceUpload.csproj -c Release -o out`

# Usage
This is a command line tool so you are going to need to open a terminal in order to run it.

Usage:

`CRMWebResourceUpload --solution <Target Solution> --source <Source Directory> [--connection-string <Connection String>]`

| Option | Short | Description |
| --- | --- | --- |
| `--solution` | `-s` | Unique name of the solution to put the web resources in. Required. |
| `--source` | `-d` | Directory containing the web resources to upload. Required. |
| `--connection-string` | `-c` | Dataverse connection string. Defaults to the `DATAVERSE_CONNECTION_STRING` environment variable. |

Prefer the environment variable in pipelines so the secret in the connection string stays out of the command line
and build logs. Run with `--help` to see all of the options.

Example:

`CRMWebResourceUpload -s CustomerSolution -d build -c "AuthType=ClientSecret; Url=https://server.crm.dynamics.com; ClientId=<app id>; ClientSecret=<secret>"`

Versions before 2.0 took positional arguments
(`CRMWebResourceUpload <Connection String> <Target Solution> <Source Directory>`). That form is no longer accepted, so
existing pipelines need to switch to the named options above.

The above example will log into the Dataverse environment located at server.crm.dynamics.com 
with the supplied application user, load all of the web resources from the build 
folder and put them in the CustomerSolution solution. 

`AuthType=Office365` (username and password) connection strings are no longer supported by Dataverse. Use `ClientSecret` or
`Certificate` with an application user for pipelines, or `OAuth` for interactive use. See
[connection strings](https://learn.microsoft.com/power-apps/developer/data-platform/xrm-tooling/use-connection-strings-xrm-tooling-connect)
for all of the options.

This also processes through all of the child folders also and create a directory structure in CRM that matches it. 

For instance if I had the following structure
- new_
    - scripts
        - contact.js
        - account.js
    - views
        - sheep.html

You would end up with the following  web resources

- new_/scripts/contact.js
- new_/scripts/account.js
- new_/views/sheep.html

## What it does with each file
- Files are matched to existing web resources by name across the whole environment, not just the target solution.
- New web resources are created in the target solution.
- Existing web resources that aren't in the target solution yet are added to it.
- Web resources are only updated when the file contents have changed.
- Everything created or updated is published at the end.
- Files with an extension that isn't a web resource type are skipped. Supported extensions are `.html`, `.htm`, `.css`, `.js`,
  `.xml`, `.png`, `.jpg`, `.jpeg`, `.gif`, `.xap`, `.xsl`, `.xslt`, `.ico`, `.svg` and `.resx` (case insensitive).

If a file fails to upload the rest are still uploaded and published, and the tool exits with a non-zero exit code so the
pipeline fails.

# Contributing
If you find a bug or need additional functionality please submit an issue. If you are feeling
generous or adventurous feel free to fix bugs or add functionality in your own fork and send us
a pull request.
