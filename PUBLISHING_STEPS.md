# Publishing Steps

This project is prepared for Paradox Mods as a new mod named `Road Construction Events`.

Published Paradox Mods id: `142520`

## First Upload

Build the mod:

```powershell
& 'C:\Users\stoot\OneDrive\Documents\New project\tools\dotnet-sdk\dotnet.exe' build 'C:\Users\stoot\OneDrive\Documents\New project\RoadConstructionEvents_src\RoadConstructionEvents\RoadConstructionEvents.csproj' -c Release
```

Publish with the CS2 ModPublisher:

```powershell
$env:DOTNET_ROLL_FORWARD='Major'
& 'C:\Users\stoot\OneDrive\Documents\New project\tools\dotnet-sdk\dotnet.exe' 'C:\Users\stoot\OneDrive\Documents\New project\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.dll' Publish 'C:\Users\stoot\OneDrive\Documents\New project\RoadConstructionEvents_src\RoadConstructionEvents\Properties\PublishConfiguration.xml' -c 'C:\Users\stoot\OneDrive\Documents\New project\RoadConstructionEvents_src\RoadConstructionEvents\publish\RoadConstructionEvents' -v
```

The first upload has already been created. Keep the published mod id in `Properties\PublishConfiguration.xml` as:

```xml
<ModId Value="142520" />
```

## Later Updates

For a new file version, update `ModVersion` and `ChangeLog`, rebuild, refresh the publish folder, then use `NewVersion` instead of `Publish`.

Use `Update` only for metadata-only changes like description, screenshots, title, tags, and access level.
