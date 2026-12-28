param(
    [switch]$Watch
)

$projectPath = "src\KubeUI.Desktop\KubeUI.Desktop.csproj"

if ($Watch) {
    dotnet watch --project $projectPath
}
else {
    dotnet run --project $projectPath
}
