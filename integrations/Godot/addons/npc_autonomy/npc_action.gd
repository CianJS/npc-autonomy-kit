class_name NpcAction
extends Resource

@export var id: String
@export var target: String
@export var partner: String
@export_range(-100, 100) var priority: int = 10
@export_range(-100, 100) var affinity: int
@export_range(0, 100) var relief: int
@export_range(0, 2147483647) var cooldown: int = 1
@export var needs_consent: bool
@export var available: bool = true


func to_profile() -> Dictionary:
	return {
		"Id": id, "Target": target, "Partner": partner, "Priority": priority,
		"Affinity": affinity, "Relief": relief, "Cooldown": cooldown,
		"NeedsConsent": needs_consent, "Available": available,
	}
