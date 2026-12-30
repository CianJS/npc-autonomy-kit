class_name NpcInfluence
extends Resource

@export var kind: String
@export var is_emotion: bool
@export_range(-100, 100) var points: int = 10


func to_profile() -> Dictionary:
	return {"Kind": kind, "IsEmotion": is_emotion, "Points": points}
