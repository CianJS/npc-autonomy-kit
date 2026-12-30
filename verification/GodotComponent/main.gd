extends Node

const Npc = preload("res://addons/npc_autonomy/autonomous_npc.gd")
const Dialogue = preload("res://addons/npc_autonomy/npc_dialogue.gd")
var dispatched := 0
var interrupted := 0


func _ready() -> void:
	if not OS.is_debug_build():
		push_error("Use the .NET editor to run the assertions.")
		get_tree().quit(1)
		return
	verify.call_deferred()


func make_npc(game: String, id: String, first: String, alt: String) -> Npc:
	var actor := Npc.new()
	actor.game = game
	actor.actor_id = id
	actor.personality = "신중함"
	actor.board = self
	actor.seconds_per_tick = 0
	var proposal := Npc.Action.new()
	proposal.id = first
	proposal.target = "shared"
	proposal.partner = "민호"
	proposal.priority = 5
	proposal.affinity = 20
	proposal.needs_consent = true
	var fallback := Npc.Action.new()
	fallback.id = alt
	fallback.priority = 15
	actor.actions.append(proposal)
	actor.actions.append(fallback)
	add_child(actor)
	return actor


func verify_change(fields: PackedStringArray) -> bool:
	var data: Dictionary = JSON.parse_string(fields[4])
	var actor := Npc.new()
	actor.game = data.Game
	actor.actor_id = data.Id
	actor.need = data.get("Need", "")
	actor.initial_need = int(data.get("InitialNeed", 0))
	actor.rise_per_tick = int(data.get("RisePerTick", 0))
	actor.seconds_per_tick = 0
	for entry in data.Actions:
		var action := Npc.Action.new()
		for key: String in entry:
			action.set(key.to_snake_case(), entry[key])
		actor.actions.append(action)
	add_child(actor)
	var first := fields[2]
	var next := fields[3]
	if not actor.step(0) or actor.action_id() != first:
		return false
	var token := actor.ticket()
	var changed := false
	match fields[0]:
		"withdraw":
			changed = actor.set_available(first, false) and not actor.finish(token, true)
		"trust":
			changed = actor.cancel(token) and actor.observe(1, "player", -30)
		"cue":
			changed = actor.cancel(token) and actor.set_priority(next, 50)
		"decline":
			changed = actor.consent(token, false)
		"failure":
			changed = actor.finish(token, false, -80)
		"cooldown":
			changed = actor.finish(token, true)
		"need":
			changed = actor.cancel(token) and actor.step(1) and actor.action_id() == first and actor.cancel(actor.ticket())
	var ok := changed and actor.step(2) and actor.action_id() == next and actor.finish(actor.ticket(), true)
	if ok:
		print("TRANSITION_PASS ", data.Game, " ", first, " -> ", next, " cause=", fields[0])
	actor.free()
	return ok


func verify_lifecycle() -> void:
	var npc := make_npc("Cafe", "owner", "brew", "wash")
	assert(npc.step(0) and npc.consent(npc.ticket(), true))
	var save := npc.capture_json()
	var reentry := []
	npc.action_cancelled.connect(func(_id, _token): reentry.append(npc.step(1)))
	remove_child(npc)
	assert(reentry == [false] and npc.ticket() == 0)
	var back := make_npc("Cafe", "owner", "brew", "wash")
	back.actions.append(null)
	assert(not back.initialize(save))
	back.actions.pop_back()
	back.seconds_per_tick = 1
	back._process(1.0)
	assert(not back.step(1) and back.ticket() == 0)
	assert(back.initialize(save) and back.step(1) and back.action_id() == "brew")
	back.free()
	add_child(npc)
	assert(npc.step(2) and npc.ticket() != 0)
	npc.free()
	assert(reentry == [false, false])


func planner(game: String, first: String, alt: String) -> Npc:
	var actor := make_npc(game, "planner", first, alt)
	actor.focus_search = true
	actor.actions[0].goal = "done"
	actor.actions[0].consumes = PackedStringArray(["ready"])
	actor.actions[0].provides = PackedStringArray(["done"])
	actor.actions[1].goal = "done"
	actor.actions[1].provides = PackedStringArray(["ready"])
	return actor


func verify_goal(game: String, first: String, alt: String) -> void:
	var limited := planner(game, first, alt)
	limited.max_steps = 1
	assert(limited.step(0) and limited.ticket() == 0)
	assert(limited.last_plan_block() == Npc.PlanBlock.BUDGET_EXHAUSTED)
	limited.free()
	var actor := planner(game, first, alt)
	assert(actor.step(0) and actor.action_id() == alt and actor.finish(actor.ticket(), true))
	assert(actor.set_fact("ready", true) and actor.step(1) and actor.action_id() == first)
	var save := actor.capture_json()
	var asking := actor.ticket()
	actor.free()
	var restored := planner(game, first, alt)
	var cancelled := []
	restored.action_cancelled.connect(func(id, token): cancelled.append([id, token]))
	assert(restored.initialize(save) and not restored.consent(asking, true))
	var current := restored.ticket()
	assert(restored.set_fact("ready", false) and cancelled == [[first, current]] and restored.ticket() == 0)
	assert(restored.step(2) and restored.action_id() == alt)
	restored.free()
	print("GODOT_GOAL_PASS ", game)


func start_npc_action(_actor: Node, _id: String, token: int) -> void:
	dispatched = token


func cancel_npc_action(_actor: Node, _id: String, token: int) -> void:
	interrupted = token


func verify_binding() -> void:
	var actor := make_npc("Garden", "gardener", "help", "water")
	actor.display_name = "민"
	actor.voice = "정중한 존댓말"
	actor.action_executor = self
	var clips := AnimationLibrary.new()
	assert(clips.add_animation(&"carry", Animation.new()) == OK)
	actor.animator = AnimationPlayer.new()
	actor.add_child(actor.animator)
	assert(actor.animator.add_animation_library(&"", clips) == OK)
	actor.actions[0].animation = &"carry"
	var influence := Npc.Influence.new()
	influence.is_emotion = true
	influence.kind = "기쁨"
	influence.points = 50
	actor.influences.append(influence)
	assert(actor.initialize())
	assert(actor.observe_interaction(1, "민호", "seed", 0, "기쁨", 90, 1, "gift"))
	assert(actor.step(1) and actor.phase() == Npc.Phase.AWAITING_CONSENT and dispatched == 0)
	assert(not actor.animator.is_playing())
	assert(actor.consent(actor.ticket(), true) and dispatched == actor.ticket())
	assert(actor.animator.current_animation == &"carry" and actor.animator.is_playing())
	assert(actor.set_available("help", false) and interrupted == dispatched and not actor.finish(dispatched, true))
	assert(not actor.animator.is_playing())
	var text := Label.new()
	var nameplate := Label.new()
	add_child(text)
	add_child(nameplate)
	var first := Dialogue.new()
	first.text_label = text
	first.speaker_label = nameplate
	actor.add_child(first)
	first.show_line("어서 와요.")
	assert(nameplate.text == "민" and text.text == "어서 와요." and not first.ask("안녕"))
	var other := Npc.new()
	other.actor_id = "guide"
	other.display_name = "안내인"
	other.enable_actions = false
	add_child(other)
	var second := Dialogue.new()
	second.character = other
	second.text_label = text
	second.speaker_label = nameplate
	add_child(second)
	second.show_line("이쪽입니다.")
	first.end_conversation()
	assert(nameplate.text == "안내인" and text.text == "이쪽입니다.")
	second.enabled = false
	assert(text.text == "" and nameplate.text == "" and other.step(1) and other.ticket() == 0)
	var bubble := Dialogue.new()
	other.add_child(bubble)
	var line := "해바라기 심는 걸 도와드릴게요."
	bubble.show_line(line)
	await get_tree().process_frame
	await get_tree().process_frame
	assert(bubble._panel.visible and bubble._body.text == line)
	assert(bubble._panel.size == bubble._panel.get_combined_minimum_size(), "oversized bubble")
	bubble.text_label = text
	await get_tree().process_frame
	await get_tree().process_frame
	assert(not bubble._panel.visible and text.text == line, "old bubble covers the new label")
	bubble.text_label = null
	await get_tree().process_frame
	await get_tree().process_frame
	assert(bubble._panel.visible and text.text == "", "stale custom text")
	bubble.default_bubble = false
	await get_tree().process_frame
	await get_tree().process_frame
	assert(not bubble._panel.visible, "bubble was disabled")
	bubble.end_conversation()
	assert(not bubble._panel.visible)
	second.free()
	actor.free()
	other.free()
	text.free()
	nameplate.free()
	print("GODOT_BINDING_PASS profile=true shared_panel=true bubble=true executor=true animation=true")


func verify() -> void:
	await verify_binding()
	verify_lifecycle()
	var cases := FileAccess.get_file_as_string("res://Games.txt").strip_edges().split("\n")
	assert(cases.size() == 7)
	for line in cases:
		assert(verify_change(line.split("\t")), line)
	var rows := ["Cafe brew wash", "Life deliver note", "Rhythm duet count",
		"Rpg heal fetch", "Sports pass screen", "Strategy ferry cart", "Survival filter boil"]
	for row in rows:
		var data: PackedStringArray = row.split(" ")
		var first := data[1]
		var alt := data[2]
		verify_goal(data[0], first, alt)
		var npc := make_npc(data[0], "누리", first, alt)
		var requests := []
		var started := []
		var stopped := []
		npc.consent_requested.connect(func(id, token): requests.append([id, token]))
		npc.action_started.connect(func(_id, token): started.append(token))
		npc.action_cancelled.connect(func(_id, token): stopped.append(token))
		assert(npc.initialize() and npc.step(0) and npc.step(0))
		assert(requests == [[first, npc.ticket()]] and not npc.finish(npc.ticket(), true))
		var other := make_npc(data[0], "지수", first, alt)
		assert(other.step(0) and other.action_id() == alt and other.finish(other.ticket(), true))
		assert(npc.consent(requests[0][1], false) and npc.step(1))
		assert(npc.action_id() == alt and npc.finish(started[0], true))
		assert(npc.allow_retry(first) and npc.step(2))
		assert(requests.size() == 2 and npc.consent(requests[1][1], true))
		assert(started.size() == 2 and started[1] != requests[1][1])
		var save := npc.capture_json()
		npc.free()
		assert(stopped == [started[1]])
		var back := make_npc(data[0], "누리", first, alt)
		back.action_started.connect(func(_id, token): started.append(token))
		assert(back.initialize(save) and back.step(2))
		assert(started.size() == 3 and started[2] != started[1] and not back.finish(started[1], true))
		assert(back.finish(started[2], true, 80) and not back.finish(started[2], true))
		assert(other.step(3) and other.action_id() == first and other.set_available(first, false))
		assert(other.ticket() == 0 and other.set_priority(alt, 20))
		back.free()
		other.free()
		print("GDSCRIPT_GAME_PASS ", data[0])
	var guest := make_npc("Life", "다미", "share", "eat")
	var memory := Npc.Memory.new()
	memory.partner = "민호"
	memory.trust_delta = -30
	guest.memories.append(memory)
	guest.need = "hunger"
	guest.initial_need = 40
	guest.rise_per_tick = 5
	guest.actions[1].relief = 60
	assert(guest.initialize() and guest.last_event_id() == 1)
	assert(not guest.observe(1, "민호", 50) and guest.step(0) and guest.action_id() == "eat")
	assert(guest.step(2) and guest.need_level() == 50 and guest.finish(guest.ticket(), true))
	assert(guest.need_level() == 0)
	guest.free()
	print("GDSCRIPT_COMPONENT_PASS games=7 restore=true stale=0 memory=true")
	get_tree().quit(0)
