# NPC Autonomy for Unreal Engine 5

Experimental source plugin for a C++ game. The Linux native ABI has been tested outside the editor. UnrealHeaderTool, the editor, Blueprint compilation and packaged builds still need verification with Unreal Engine installed.

1. Extract NpcAutonomy into the project's Plugins directory.
2. With .NET 11 SDK, PowerShell 7 and the [Native AOT build tools](https://learn.microsoft.com/dotnet/core/deploying/native-aot/) for your host, run `pwsh -File Build-Native.ps1` from this plugin directory. The game does not need a .NET runtime. Match the architecture of your editor and target. Windows and Linux builds target x64, macOS builds target arm64 only.
3. Generate project files, build the editor target, enable NPC Autonomy Kit and restart the editor. Rebuild after ABI changes with the editor closed. Native AOT libraries must remain loaded until process exit.
4. Add NPC Autonomy Component to an actor. Give each actor a unique Actor Id. Add actions with distinct Ids. Assign the same Shared Board actor to NPCs competing for the same Target. In multiplayer, run decisions and apply effects on the authoritative game instance.
5. Bind Consent Requested, Action Started and Action Cancelled. Call Initialize Npc with an empty string for a new game or a saved Capture Json string before the first Step. If the first initialization fails, Step waits for an explicit successful retry. Set Seconds Per Tick to zero for manual stepping. Recheck world availability on load.
6. Use Consent with the request ticket. Approval issues a fresh running ticket. Pass it to Finish when the game confirms the result. Discard late callbacks. Use Set Available when targets disappear and Allow Retry after renewed permission. Persist the game world separately.

For dialogue without scheduled actions, turn off Enable Actions and call Initialize NPC first. Bind Dialogue Changed to your own widget, call Show Line with game-supplied FText and Hide Line when finished. Use Character Id to clear only the current speaker on an empty line. This experimental binding has no built-in widget or inference client.

Observe Interaction can record a direct event and its emotion. Use an increasing event id. Set Influences to adjust choices involving the same partner. Record Interactions, Record Emotions and Learn From Results apply to new events or outcomes. Rebuild the native library before using these settings.

Keep game state, saves and integer tickets on the game thread. Edit profiles before initialization. The native shim handles decisions and reservations. The game owns movement, effects, replication, model integration and platform signing. Include third-party runtime notices when distributing native binaries.
