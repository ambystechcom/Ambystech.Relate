param(
    [Parameter(Mandatory)][string] $PackageDirectory,
    [Parameter(Mandatory)][string] $Version
)

# Run the integration suite as an external NuGet consumer, including native resolution.
$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path $PackageDirectory).Path
$consumer = Join-Path ([IO.Path]::GetTempPath()) ("relate-consumer-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $consumer | Out-Null
$testSource = Join-Path $PSScriptRoot '../tests/Ambystech.Relate.AgentFramework.Tests'
Copy-Item "$testSource/GraphContextTests.cs" $consumer
[xml]$project = Get-Content "$testSource/Ambystech.Relate.AgentFramework.Tests.csproj" -Raw
$reference = $project.SelectSingleNode('//ProjectReference')
$package = $project.CreateElement('PackageReference')
$package.SetAttribute('Include', 'Ambystech.Relate.AgentFramework')
$package.SetAttribute('Version', $Version)
$null = $reference.ParentNode.ReplaceChild($package, $reference)
$native = $project.SelectSingleNode('//None')
$null = $native.ParentNode.RemoveChild($native)
foreach ($property in @{ImplicitUsings='enable'; Nullable='enable'; LangVersion='latest'}.GetEnumerator()) {
    $element = $project.CreateElement($property.Key)
    $element.InnerText = $property.Value
    $null = $project.Project.PropertyGroup.AppendChild($element)
}
$path = Join-Path $consumer 'Consumer.csproj'
$project.Save($path)
$config = Join-Path $consumer 'NuGet.Config'
$escapedFeed = [Security.SecurityElement]::Escape($feed)
@"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$escapedFeed" />
    <add key="public" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Ambystech.Relate*" /></packageSource>
    <packageSource key="public"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content $config
dotnet restore $path --packages (Join-Path $consumer 'obj/cache') --configfile $config
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet test $path --no-restore -c Release
exit $LASTEXITCODE
