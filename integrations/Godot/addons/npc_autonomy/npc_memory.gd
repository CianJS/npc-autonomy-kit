class_name NpcMemory
extends Resource

@export var partner: String
@export_range(-100, 100) var trust_delta: int
@export var emotion: String
@export_range(0, 100) var intensity: int


func to_profile() -> Dictionary:
	return {"Partner": partner, "TrustDelta": trust_delta, "Emotion": emotion, "Intensity": intensity}
