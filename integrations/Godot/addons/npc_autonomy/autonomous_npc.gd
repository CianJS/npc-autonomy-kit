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
const Bridge = preload("res://addons/npc_autonomy/NpcBridge.cs")

@export var game: String = "game"
@export var actor_id: String = "npc"
@export var personality: String = "steady"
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
## Set to zero to use the game clock via step().
@export_range(0.0, 60.0, 0.01, "or_greater") var seconds_per_tick: float = 1.0

var _actor: RefCounted
var _initialization_failed := false
var _in_tree := false
var _elapsed: float
var _notified: int


func initialize(save: String = "") -> bool:
	if _actor != null:
		return false
	_initialization_failed = true
	if actions.has(null) or memories.has(null):
		return false
	var profile := {
		"Game": game, "Id": actor_id, "Personality": personality,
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
		action_started.emit(action_id(), ticket())


func consent(token: int, granted: bool) -> bool:
	if _actor == null or not _actor.Consent(token, granted):
		return false
	_notify()
	return true


func finish(token: int, success: bool, rating: int = 0) -> bool:
	return _actor != null and _actor.Finish(token, success, rating)


func cancel(token: int) -> bool:
	var id := action_id()
	if _actor == null or not _actor.Cancel(token):
		return false
	action_cancelled.emit(id, token)
	return true


func set_available(id: String, value: bool) -> bool:
	var previous := ticket()
	if _actor == null or not _actor.SetAvailable(id, value):
		return false
	if previous != 0 and ticket() == 0:
		action_cancelled.emit(id, previous)
	return true


func set_priority(id: String, value: int) -> bool:
	return _actor != null and _actor.SetPriority(id, value)


func set_fact(id: String, present: bool) -> bool:
	var previous := ticket()
	var action := action_id()
	if _actor == null or not _actor.SetFact(id, present):
		return false
	if previous != 0 and ticket() == 0:
		action_cancelled.emit(action, previous)
	return true


func allow_retry(id: String) -> bool:
	return _actor != null and _actor.AllowRetry(id)


func observe(event_id: int, partner: String, trust_delta: int) -> bool:
	return _actor != null and _actor.Observe(event_id, partner, trust_delta)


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
