# NPC Autonomy Kit for Godot .NET

Extract the archive at the project root. Add this line inside your existing C# project's Project element and build once.

    <Import Project="addons/npc_autonomy/NpcAutonomy.props" />

The editor discovers the AutonomousNpc Node and the NpcAction and NpcMemory Resources via class_name. There is no editor plugin to enable. A GDScript game can preload res://addons/npc_autonomy/autonomous_npc.gd, allocate an instance, configure it and connect its consent_requested, action_started and action_cancelled signals.

Call initialize() after assigning the profile, or initialize(save) with an opaque string from capture_json(). Do this on a new actor. Use the initial profile to define the action set and set_available to recheck targets before step. With seconds_per_tick = 0 the game supplies absolute simulation ticks.

Use consent(ticket, false) to refuse a proposal and allow_retry(id) only after renewed permission. An approval starts work with a new ticket. Call finish(ticket, success, rating) once the game confirms the outcome. Do not parse the save in GDScript or pass tickets through a floating-point value. Removing an actor from the tree cancels its current action.

If initialize(save) fails on a new node, retry it explicitly. The timer and step() will wait. A cancellation signal emitted on exit cannot restart work before the node reenters the tree.

See docs/engine-adapters.md in the source repository for a complete example and verified targets.
