# Smart Repairs Secondary Upload

This branch is configured as a separate Paradox Mods upload named `Road Construction Smart Repairs`.

It intentionally uses a different mod key and assembly:

- Mod key: `RoadConstructionSmartRepairs`
- DLL: `RoadConstructionSmartRepairs.dll`
- Publish config: `Properties\PublishConfiguration_SmartRepairs.xml`

Use `Publish` for the first upload of this secondary mod. After Paradox assigns a new id, add:

```xml
<ModId Value="NEW_ID_HERE" />
```

to `Properties\PublishConfiguration_SmartRepairs.xml`, then use `NewVersion` for later file updates.
