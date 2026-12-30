# NPC Autonomy Kit for Godot .NET

Extract the archive at the project root. Add this line inside your existing C# project's Project element and build once.

    <Import Project="addons/npc_autonomy/NpcAutonomy.props" />

## Bind a character

Place an AutonomousNpc Node under the game character. The editor discovers it and the NpcAction, NpcInfluence and NpcMemory resources via class_name. Set a unique actor_id, display_name, personality and voice. Disable enable_actions for speakers without actions. Choose whether new interactions, their emotions and action ratings are recorded. A GDScript game can also preload res://addons/npc_autonomy/autonomous_npc.gd, allocate an instance, configure it and connect its consent_requested, action_started and action_cancelled signals.

## Connect dialogue

Add an NpcDialogue child or assign its character in the Inspector. Call `show_line("Hello!")` from a game event. The built-in bubble follows a 2D or 3D anchor. Assign existing Label nodes to text_label, speaker_label and status_label to use your HUD instead. Optionally link a portrait and TextureRect. Multiple speakers can use the same text_label. For custom controls, disable default_bubble and connect dialogue_changed and dialogue_cleared. Treat the content as plain text. Call hide_line() to dismiss or end_conversation() to reset the exchange. Set visible_seconds to zero for manual dismissal.

The archive includes a loopback client. It does not include model weights or a server. To generate Korean dialogue, start a compatible conversation server and assign the same NpcLocalModel node with its Port to each participating view. Turn on enable_model, set listener_id, listener_name and situation. Connect a LineEdit's text_submitted to ask or call speak with the current situation. Show Model Indicator and Show Response Time work independently. Leave NpcDialogue out entirely on silent NPCs.

Use observe_interaction to record an event on the actor. Only direct memories involving the listener can enter dialogue. Map their kinds to public facts in public_memories, e.g. `{"seed": "해바라기 씨앗을 받았다"}`. An empty dictionary shares no memory descriptions. Update the listener and situation or end the conversation when the scene changes.

## Connect gameplay

Assign an AnimationPlayer to animator and set animation on each NpcAction that uses it. To start and cancel movement, drag a node with `start_npc_action(npc, id, token)` and `cancel_npc_action(npc, id, token)` into action_executor. Preserve the original token for completion. Use one path to start the work.

Call initialize() after assigning the profile, or initialize(save) with an opaque string from capture_json(). Do this on a new actor. Use the initial profile to define the action set and set_available to recheck targets before step. With seconds_per_tick = 0 the game supplies absolute simulation ticks.

Use consent(ticket, false) to refuse a proposal and allow_retry(id) only after renewed permission. An approval starts work with a new ticket. Call finish(ticket, success, rating) once the game confirms the outcome. Do not parse the save in GDScript or pass tickets through a floating-point value. Removing an actor from the tree cancels its current action.

If initialize(save) fails on a new node, retry it explicitly. The timer and step() will wait. A cancellation signal emitted on exit cannot restart work before the node reenters the tree.

See docs/engine-adapters.md in the source repository for a complete example and verified targets.
