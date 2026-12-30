extends SceneTree

# Optional integration test. Run only against a local, already started conversation model.
const Character = preload("res://addons/npc_autonomy/autonomous_npc.gd")
const Dialogue = preload("res://addons/npc_autonomy/npc_dialogue.gd")
const Provider = preload("res://addons/npc_autonomy/NpcLocalModel.cs")


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var provider := Provider.new()
	provider.Port = int(OS.get_cmdline_user_args()[0])
	root.add_child(provider)
	var npc := Character.new()
	npc.actor_id = "flower"
	npc.display_name = "봄"
	npc.personality = "다정한 정원사"
	npc.voice = "짧고 다정한 존댓말"
	npc.enable_actions = false
	npc.seconds_per_tick = 0
	root.add_child(npc)
	var view := Dialogue.new()
	view.local_model = provider
	view.enable_model = true
	view.show_response_time = true
	view.listener_name = "민"
	view.situation = "정원에서 민과 함께 해바라기를 심으려고 한다"
	view.public_memories["seed"] = "민에게 해바라기 씨앗을 받았다"
	view.text_label = Label.new()
	view.status_label = Label.new()
	view.speaker_label = Label.new()
	for label in [view.text_label, view.status_label, view.speaker_label]:
		root.add_child(label)
	npc.add_child(view)
	if not npc.initialize() or not npc.observe_interaction(1, "player", "seed", 15, "기쁨", 90):
		quit(1)
		return
	if not view.ask("우리 무슨 꽃을 심을까요?"):
		quit(2)
		return
	var busy := false
	var start := Time.get_ticks_msec()
	while view.text_label.text.is_empty() and Time.get_ticks_msec() - start < 15000:
		busy = busy or view.status_label.text == "Local AI …"
		await process_frame
	var line := view.text_label.text
	var status := view.status_label.text
	if line.is_empty() or not busy or view.speaker_label.text != "봄" or not status.begins_with("Local AI  ") or not status.ends_with(" ms"):
		print("GODOT_LIVE_FAIL busy=", busy, " status=", status)
		quit(3)
		return
	view.show_model_indicator = false
	await process_frame
	await process_frame
	if view.status_label.text != status.trim_prefix("Local AI  "):
		quit(4)
		return
	view.show_response_time = false
	await process_frame
	await process_frame
	if not view.status_label.text.is_empty() or view.text_label.text != line:
		quit(5)
		return
	print("GODOT_LIVE_PASS busy=", busy, " status=", status, " toggles=independent reply=", line)
	view.end_conversation()
	quit(0)
