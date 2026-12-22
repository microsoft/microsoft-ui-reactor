**Reactor {{VERSION}}**

Microsoft's release pipeline built and signed the files below from this tag. The packages are also on NuGet.org.

| File | What it is |
|---|---|
| `Microsoft.UI.Reactor.{{VERSION}}.nupkg` | The framework, with its analyzers and the agent kit under `agentkit/`. [NuGet.org](https://www.nuget.org/packages/Microsoft.UI.Reactor/{{VERSION}}) |
| `Microsoft.UI.Reactor.Advanced.{{VERSION}}.nupkg` | Optional Win2D and advanced controls. [NuGet.org](https://www.nuget.org/packages/Microsoft.UI.Reactor.Advanced/{{VERSION}}) |
| `Microsoft.UI.Reactor.Devtools.{{VERSION}}.nupkg` | **Deprecated.** The component preview host that the VS Code and Visual Studio previews use, referenced from Debug builds. Inspect apps with the WinUI DevTools instead: `winapp run . --devtools on`. [NuGet.org](https://www.nuget.org/packages/Microsoft.UI.Reactor.Devtools/{{VERSION}}) |
| `reactor-skill-kit-{{VERSION}}.zip` | The agent skills and the `mur` CLI for x64 and Arm64. Extract it and run `.\install-skill-kit.ps1` from the `reactor` folder. Needs the .NET 10 runtime. |
| `Reactor.VsExtension.vsix` | The Reactor Preview extension for Visual Studio 2026. It's the most experimental part of Reactor. Close Visual Studio and double-click the file to install it. See the [Extensions guide](https://github.com/microsoft/microsoft-ui-reactor/blob/{{TAG}}/docs/guide/vs-extension.md). |

Most apps reference the package from NuGet.org:

```xml
<PackageReference Include="Microsoft.UI.Reactor" Version="{{VERSION}}" />
```

New apps start from the Windows App SDK template: `winapp new -t reactor -n MyApp`. See [Install Reactor](https://github.com/microsoft/microsoft-ui-reactor/blob/{{TAG}}/docs/guide/install.md) and the [changelog](https://github.com/microsoft/microsoft-ui-reactor/blob/{{TAG}}/CHANGELOG.md).
