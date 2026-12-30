class_name AutonomousNpc
extends Node

## Attach to a Node and connect the signals before the first simulation step.
signal consent_requested(action_id: String, ticket: int)
signal action_started(action_id: String, ticket: int)
signal action_cancelled(action_id: String, ticket: int)

enum Phase { IDLE, AWAITING_CONSENT, RUNNING }
enum PlanBlock { NONE, NO_ROUTE, BUDGET_EXHAUSTED }

const Action = preload("res://addons/npc_autonomy/npc_action.gd")
const Memory = preload("res://addons/npc_autonomy/npc_memory.gd")
const Influence = preload("res://addons/npc_autonomy/npc_influence.gd")
const Bridge = preload("res://addons/npc_autonomy/NpcBridge.cs")

@export var game: String = "game"
@export var actor_id: String = "npc"
@export var display_name: String
@export var personality: String = "steady"
@export var voice: String = "natural"
@export var enable_actions := true
@export var record_interactions := true
@export var record_emotions := true
@export var learn_from_results := true
@export var influences: Array[Influence] = []
@export var need: String
@export_range(0, 100) var initial_need: int
@export_range(-100, 100) var rise_per_tick: int
@export var memories: Array[Memory] = []
@export var actions: Array[Action] = []
@export var focus_search: bool = true
@export_range(1, 512) var max_steps: int = 16
@export_range(1, 512) var max_states: int = 64
## Assign the same node to actors competing for targets.
@export var board: Node
## Optional node with start_npc_action(npc, id, token) and cancel_npc_action(npc, id, token).
@export var action_executor: Node
@export var animator: AnimationPlayer
## Set to zero to use the game clock via step().
@export_range(0.0, 60.0, 0.01, "or_greater") var seconds_per_tick: float = 1.0

var _actor: RefCounted
var _initialization_failed := false
var _in_tree := false
var _elapsed: float
var _notified: int
var _executor: Node
var _playing: StringName


func initialize(save: String = "") -> bool:
	if _actor != null:
		return false
	_initialization_failed = true
	if actions.has(null) or memories.has(null) or influences.has(null):
		return false
	var profile := {
		"Game": game, "Id": actor_id, "Personality": personality,
		"DisplayName": display_name, "Voice": voice, "EnableActions": enable_actions,
		"RecordInteractions": record_interactions, "RecordEmotions": record_emotions,
		"LearnFromResults": learn_from_results,
		"Influences": influences.map(func(i): return i.to_profile()),
		"Need": need, "InitialNeed": initial_need, "RisePerTick": rise_per_tick,
		"FocusSearch": focus_search, "MaxSteps": max_steps, "MaxStates": max_states,
		"Memories": memories.map(func(m): return m.to_profile()),
		"Actions": actions.map(func(a): return a.to_profile())
	}
	var candidate: RefCounted = Bridge.new()
	if not candidate.Open(JSON.stringify(profile), save, board):
		return false
	_actor = candidate
	_initialization_failed = false
	return true


func _enter_tree() -> void:
	_in_tree = true


func _process(delta: float) -> void:
	if seconds_per_tick <= 0 or _initialization_failed:
		return
	_elapsed += delta
	if _elapsed >= seconds_per_tick:
		_elapsed = 0.0
		if not step(sim_tick() + 1):
			set_process(false)
			push_error("NPC step failed. Check the profile and simulation clock.")


func _exit_tree() -> void:
	# is_inside_tree() is still true inside synchronous cancellation callbacks.
	_in_tree = false
	_elapsed = 0.0
	if _actor != null:
		_actor.EndConversation()
	if ticket() != 0:
		cancel(ticket())


func step(tick: int) -> bool:
	if not _in_tree or _initialization_failed or (_actor == null and not initialize()) or not _actor.Step(tick):
		return false
	_notify()
	return true


func _notify() -> void:
	if ticket() == 0 or _notified == ticket():
		return
	_notified = ticket()
	if phase() == Phase.AWAITING_CONSENT:
		consent_requested.emit(action_id(), ticket())
	else:
		var id := action_id()
		var token := ticket()
		action_started.emit(id, token)
		if token != ticket():
			return
		if is_instance_valid(animator):
			for job in actions:
				if job.id == id and job.animation != &"" and animator.has_animation(job.animation):
					_playing = job.animation
					animator.play(_playing)
					break
		if is_instance_valid(action_executor):
			if not action_executor.has_method("start_npc_action") or not action_executor.has_method("cancel_npc_action"):
				push_error("Action executor needs start_npc_action and cancel_npc_action.")
				cancel(token)
				return
			_executor = action_executor
			_executor.call("start_npc_action", self, id, token)


func consent(token: int, granted: bool) -> bool:
	if _actor == null or not _actor.Consent(token, granted):
		return false
	_notify()
	return true


func finish(token: int, success: bool, rating: int = 0) -> bool:
	if _actor == null or not _actor.Finish(token, success, rating):
		return false
	_executor = null
	_playing = &""
	return true


func _cancelled(id: String, token: int) -> void:
	var owner := _executor
	_executor = null
	if is_instance_valid(animator) and _playing != &"" and animator.current_animation == _playing:
		animator.stop()
	_playing = &""
	if is_instance_valid(owner):
		owner.call("cancel_npc_action", self, id, token)
	action_cancelled.emit(id, token)


func cancel(token: int) -> bool:
	var id := action_id()
	if _actor == null or not _actor.Cancel(token):
		return false
	_cancelled(id, token)
	return true


func set_available(id: String, value: bool) -> bool:
	var previous := ticket()
	if _actor == null or not _actor.SetAvailable(id, value):
		return false
	if previous != 0 and ticket() == 0:
		_cancelled(id, previous)
	return true


func set_priority(id: String, value: int) -> bool:
	return _actor != null and _actor.SetPriority(id, value)


func set_fact(id: String, present: bool) -> bool:
	var previous := ticket()
	var action := action_id()
	if _actor == null or not _actor.SetFact(id, present):
		return false
	if previous != 0 and ticket() == 0:
		_cancelled(action, previous)
	return true


func allow_retry(id: String) -> bool:
	return _actor != null and _actor.AllowRetry(id)


func observe(event_id: int, partner: String, trust_delta: int) -> bool:
	return _actor != null and _actor.Observe(event_id, partner, trust_delta)


func observe_interaction(event_id: int, partner: String, kind: String, trust_delta: int,
		emotion := "", intensity := 0, decay := 1, memory_key := "") -> bool:
	return _actor != null and _actor.Interaction(event_id, partner, kind, trust_delta, emotion, intensity, decay, memory_key)


func dialogue_actor() -> RefCounted:
	if not _in_tree or _initialization_failed:
		return null
	if _actor == null and not initialize():
		return null
	return _actor


func capture_json() -> String:
	return _actor.Capture() if _actor != null else ""


func sim_tick() -> int:
	return _actor.SimTick() if _actor != null else 0


func last_event_id() -> int:
	return _actor.LastEvent() if _actor != null else 0


func ticket() -> int:
	return _actor.Ticket() if _actor != null else 0


func phase() -> int:
	return _actor.Phase() if _actor != null else Phase.IDLE


func last_plan_block() -> int:
	return _actor.LastPlanBlock() if _actor != null else PlanBlock.NONE


func action_id() -> String:
	return _actor.ActionId() if _actor != null else ""


func need_level() -> int:
	return _actor.NeedLevel() if _actor != null else initial_need
