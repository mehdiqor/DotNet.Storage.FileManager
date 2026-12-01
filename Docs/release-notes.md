# 2.0.0-preview.2

The public NuGet family uses the `DotNet.Storage.FileManager` prefix. Assemblies and C# namespaces retain their `FileManager` names. Consumers of the local preview.1 feed must replace their package references. The public NuGet ID `FileManager` belongs to another project.

This preview adds verified object migration, opt-in native media processing, delayed representation retirement, historical import and package-only adoption samples. Existing file references use the same logical file IDs. Run metadata migrations before serving during upgrades. Storage locations must stay registered while older representations or staging sessions remain reachable.

For a new host, see [public API](public-api.md), [operations](operations.md) and [historical import](historical-import.md). Packages include MIT metadata, the license text, XML documentation, repository provenance, and a separate symbol package. This is a local release candidate.