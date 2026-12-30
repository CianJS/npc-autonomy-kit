class_name NpcDialogue
extends Node

## indicator is Hidden (0), Generating (1), or Generated (2). Elapsed time is -1 when hidden.
signal dialogue_changed(actor: Node, speaker: String, text: String, indicator: int, elapsed_ms: int)
signal dialogue_cleared(actor: Node)

const Npc = preload("res://addons/npc_autonomy/autonomous_npc.gd")
const OWNER := &"_npc_dialogue_owner"

@export var character: Npc
@export var enabled := true:
	set(value):
		enabled = value
		if not value:
			end_conversation()
@export_group("Presentation")
@export var text_label: Label
@export var speaker_label: Label
@export var status_label: Label
@export var portrait: Texture2D
@export var portrait_view: TextureRect
@export var default_bubble := true
@export var anchor: Node
@export var offset := Vector2(0, -16)
@export_range(0, 120, 0.1) var visible_seconds := 5.0
@export var show_model_indicator := true
@export var show_response_time := false
@export_group("Optional generation")
@export var enable_model := false
@export var local_model: Node
@export var while_working := false
@export var listener_id := "player"
@export var listener_name := "Player"
@export var situation: String
## Direct memory kind → public description. Only applies to events involving the listener.
@export var public_memories: Dictionary = {}
@export_range(1, 60000) var timeout_milliseconds := 12000

var _actor: RefCounted
var _source: Npc
var _model: Node
var _request: Array = []
var _panel: PanelContainer
var _bound_label: Label
var _using_bubble := false
var _body: Label
var _header: Label
var _waiting := false
var _line := ""
var _remaining := 0.0
var _indicator := 0
var _elapsed := -1


func _ready() -> void:
	if not character:
		character = get_parent() as Npc
	set_process(_waiting or not _line.is_empty())


func _bind() -> bool:
	if not enabled or not is_inside_tree() or not is_instance_valid(character):
		return false
	if _source != character:
		end_conversation()
		_source = character
	_actor = character.dialogue_actor()
	return _actor != null


func show_line(text: String) -> void:
	if text.strip_edges().is_empty():
		hide_line()
	elif _bind():
		hide_line()
		_show(text)


func ask(input: String = "") -> bool:
	if _waiting or not enable_model or not is_instance_valid(local_model) or not _bind():
		return false
	if not _actor.Request(local_model, listener_id, listener_name, situation, input, while_working,
			timeout_milliseconds, _describe_memory):
		return false
	hide_line()
	_waiting = true
	_model = local_model
	_request = [listener_id, listener_name, situation, while_working]
	set_process(true)
	_render(true)
	return true


func _describe_memory(kind: String) -> String:
	return public_memories.get(kind, "") as String


func speak(context: String) -> bool:
	situation = context
	return ask()


func _process(delta: float) -> void:
	if not is_instance_valid(_source) or _source != character or not _source.is_inside_tree():
		end_conversation()
		return
	if not _request.is_empty() and (not enable_model or not is_instance_valid(_model) or _model != local_model or
			not _model.is_inside_tree() or listener_id != _request[0] or listener_name != _request[1] or
			situation != _request[2] or while_working != _request[3]):
		end_conversation()
		return
	if _waiting:
		if not _actor.Pending():
			hide_line()
			return
		if _actor.ReadyToSpeak():
			var text: String = _actor.Present(listener_id, listener_name, situation, while_working)
			_waiting = false
			if text.is_empty():
				hide_line()
				return
			_show(text)
			return
	elif visible_seconds > 0:
		_remaining -= delta
		if _remaining <= 0:
			hide_line()
			return
	_render(false)
	_place_bubble()


func _show(text: String) -> void:
	_line = text
	_remaining = visible_seconds
	set_process(true)
	_render(true)


func _render(force: bool) -> void:
	var indicator: int = _actor.Indicator() if _model and show_model_indicator else 0
	var elapsed: int = _actor.ResponseTime() if _model and show_response_time else -1
	var use_bubble := not is_instance_valid(text_label) and default_bubble
	if not force and _indicator == indicator and _elapsed == elapsed and _bound_label == text_label and _using_bubble == use_bubble:
		return
	if _bound_label != text_label:
		_clear_label(_bound_label)
		_bound_label = text_label
	_using_bubble = use_bubble
	_indicator = indicator
	_elapsed = elapsed
	var status := ["", "Local AI …", "Local AI"][indicator] as String
	if elapsed >= 0:
		status = (status + "  " + str(elapsed) + " ms").strip_edges()
	var speaker: String = _actor.Speaker()
	if is_instance_valid(text_label):
		var previous: int = text_label.get_meta(OWNER, 0)
		if previous and previous != get_instance_id() and is_instance_id_valid(previous):
			var other := instance_from_id(previous) as NpcDialogue
			if other:
				other.hide_line()
	_write(text_label, _line)
	var showing := not _line.is_empty() or not status.is_empty()
	_write(speaker_label, speaker if showing else "")
	_write(status_label, status)
	if is_instance_valid(portrait_view):
		portrait_view.set_meta(OWNER, get_instance_id())
		portrait_view.texture = portrait if showing else null
	if _using_bubble:
		if not _panel:
			_make_bubble()
		_header.text = speaker + "    " + status
		_body.text = _line
		_body.visible = not _line.is_empty()
		_panel.visible = _body.visible or indicator != 0
		_panel.reset_size()
		_place_bubble()
	elif _panel:
		_panel.hide()
	dialogue_changed.emit(_source, speaker, _line, indicator, elapsed)


func _write(label: Label, text: String) -> void:
	if is_instance_valid(label):
		label.set_meta(OWNER, get_instance_id())
		label.text = text


func _clear_label(label: Label) -> void:
	if is_instance_valid(label) and label.get_meta(OWNER, 0) == get_instance_id():
		label.text = ""
		label.remove_meta(OWNER)


func hide_line() -> void:
	if _waiting and _actor:
		_actor.EndConversation()
	var was_visible := _waiting or not _line.is_empty()
	_waiting = false
	_model = null
	_request.clear()
	_line = ""
	_indicator = 0
	_elapsed = -1
	set_process(false)
	if _panel:
		_panel.hide()
	for label in [_bound_label, speaker_label, status_label]:
		_clear_label(label)
	_bound_label = null
	_using_bubble = false
	if is_instance_valid(portrait_view) and portrait_view.get_meta(OWNER, 0) == get_instance_id():
		portrait_view.texture = null
		portrait_view.remove_meta(OWNER)
	if was_visible and is_instance_valid(_source):
		dialogue_cleared.emit(_source)


func end_conversation() -> void:
	hide_line()
	if _actor:
		_actor.EndConversation()
	_actor = null
	_source = null


func _exit_tree() -> void:
	end_conversation()


func _make_bubble() -> void:
	var layer := CanvasLayer.new()
	layer.layer = 10
	add_child(layer)
	_panel = PanelContainer.new()
	_panel.name = "SpeechBubble"
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	# A wrapped label can initially report one line per character until its width settles.
	_panel.minimum_size_changed.connect(_panel.reset_size)
	var style := StyleBoxFlat.new()
	style.bg_color = Color("171e2cf2")
	style.set_corner_radius_all(10)
	style.set_content_margin_all(12)
	style.shadow_size = 4
	style.shadow_color = Color(0, 0, 0, 0.2)
	_panel.add_theme_stylebox_override("panel", style)
	layer.add_child(_panel)
	var stack := VBoxContainer.new()
	stack.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.add_child(stack)
	_header = Label.new()
	_header.add_theme_color_override("font_color", Color("77e8c6"))
	stack.add_child(_header)
	_body = Label.new()
	_body.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_body.custom_minimum_size.x = clampf(get_viewport().get_visible_rect().size.x - 48, 48, 290)
	stack.add_child(_body)


func _place_bubble() -> void:
	if not _using_bubble or not _panel or (_line.is_empty() and _indicator == 0):
		return
	var bounds := get_viewport().get_visible_rect().size
	_body.custom_minimum_size.x = clampf(bounds.x - 48, 48, 290)
	var point := Vector2(bounds.x / 2, bounds.y - 32)
	var origin := anchor if is_instance_valid(anchor) else _source.get_parent()
	if origin is CanvasItem:
		point = origin.get_global_transform_with_canvas().origin
	elif origin is Node3D:
		var camera := get_viewport().get_camera_3d()
		if not camera or camera.is_position_behind(origin.global_position):
			_panel.hide()
			return
		point = camera.unproject_position(origin.global_position)
	_panel.visible = Rect2(Vector2.ZERO, bounds).has_point(point)
	_panel.position = (point + offset - Vector2(_panel.size.x / 2, _panel.size.y)).clamp(Vector2.ZERO, (bounds - _panel.size).max(Vector2.ZERO))
