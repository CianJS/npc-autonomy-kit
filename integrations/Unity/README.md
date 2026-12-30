# NPC Autonomy Kit for Unity 6

## Bind a character

Add **NPC Autonomy → Autonomous NPC** to the character you already use. Give it a unique, persistent Profile Id. Set the name, personality and voice in Profile. To reuse settings choose **Create → NPC Autonomy → Character Profile**, then drag that asset into Template. Id and an optional display name stay local to each character. Configure the profile before the first use or load.

For a guide who only speaks, uncheck **Enable Actions**. For a silent unit, leave NPC Dialogue off the object. Choose whether this character should record interactions, add emotions to them and learn from action results. These switches affect new observations and outcomes and keep previously saved memories.

## Connect your UI

1. Click **Add NPC Dialogue**. In Play Mode, click **Preview UI without a model**. The default bubble follows Anchor or the actor. It needs a main camera. Assign a styled NPC Bubble prefab to View for a custom font, colors, camera or offset.
2. To reuse an existing HUD, add **NPC Dialogue Panel** to a scene object. Wire Text Changed and Speaker Changed to the labels' dynamic string setters. Disable rich text. Status Changed, Portrait Changed and Visibility Changed are optional. Drag this panel into View on each speaker. A newer speaker dismisses the previous owner's pending line. A game component implementing `INpcDialogueView` can also render and clear its own UI.
3. Call `ShowLine("Hello!")` from a game event, `Hide()` to dismiss, or `EndConversation()` to forget this short exchange. Set Visible Seconds to zero for manual dismissal. Keep the dialogue component enabled while it owns the UI.

For **optional** local Korean dialogue, install the separate `com.cianjs.npc-local-llm` package and start a compatible local conversation server. Share one **NPC Local Model** by dragging it into Local Model on each participant. Enable Model, set Port, Listener Id, Listener Name and Situation, then wire an input field to `Ask(string)` or an event to `Speak(string situation)`. A custom `DialogueService` can be assigned with `SetService`. Show Model Indicator and Show Response Time are independent. Generation failure leaves the game in control.

Use `ObserveInteraction` to record an event on the same actor. In Public Memories map a kind such as `seed` to a public fact such as “해바라기 씨앗을 받았다”. By default no memory description is sent. Only direct memories involving this listener qualify. Use the DescribeMemory callback for dynamic permission checks. Update the situation and listener as the game changes. Enable While Working only if talking is permitted during that action.

## Connect gameplay

Give each action a unique Id. A higher Priority or Affinity makes an eligible action more attractive. Use the same NPC Board on actors competing for the same exclusive Target. A Partner identifies someone remembered by this NPC.

Assign **NPC Action Relay** to Action Executor and bind a Started and Cancelled event for each action ID. Alternatively implement `INpcActionExecutor` in your movement or animation script. The kit dispatches the command. Your game moves the character, applies the effect and reports the outcome. Use a single path to start the work.

Set **Seconds Per Tick** to 0 when the game owns the clock. Wire Consent Requested and Action Started before calling Step. Each event supplies the action ID and a 64-bit ticket. A successful Consent issues a new ticket. Call Finish with the running ticket once the game has confirmed the outcome. Ignore stale callbacks. Stop movement or animations on Action Cancelled. Use SetAvailable when a target disappears.

CaptureJson stores the NPC alongside your own world save. LoadJson into a fresh component before using it. Restore scene state and availability before Step. The first Step delivers the resumed action with a fresh ticket. Disabling a component cancels its live action and releases its target.

If LoadJson throws on a fresh component, Step returns false until you retry with a valid save. Use a new component to start over.

This package bundles the portable core and declares Unity's Newtonsoft JSON and IMGUI dependencies. Remove any manually copied duplicate DLLs before installing it. No weights or inference server are included. Full examples and platform limits are in the repository's docs/engine-adapters.md.
