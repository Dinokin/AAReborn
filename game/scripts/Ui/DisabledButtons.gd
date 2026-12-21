extends Node

var grayscale := ShaderMaterial.new()


func _ready() -> void:
	grayscale.shader = preload("res://game/shaders/ui/disabled_button.gdshader")
	get_tree().node_added.connect(_on_node_added)


func _on_node_added(node: Node) -> void:
	if node is BaseButton:
		var refresh := _refresh.bind(node)
		if not node.draw.is_connected(refresh):
			node.draw.connect(refresh)
	elif node is CanvasItem:
		var disabled := node.get_parent().has_meta(&"_grayed_out")
		if disabled != node.has_meta(&"_grayed_out"):
			_set_grayscale(node, disabled)


func _refresh(button: BaseButton) -> void:
	if button.disabled != button.has_meta(&"_grayed_out"):
		_apply(button, button.disabled)


func _apply(item: CanvasItem, disabled: bool) -> void:
	_set_grayscale(item, disabled)

	for index in item.get_child_count():
		var child := item.get_child(index)
		if child is CanvasItem and not child is BaseButton:
			_apply(child, disabled)


func _set_grayscale(item: CanvasItem, disabled: bool) -> void:
	if disabled:
		item.set_meta(&"_grayed_out", true)
	else:
		item.remove_meta(&"_grayed_out")

	# DEVIATION: The old tint left colored icons and fills visible. Desaturate each layer after shading.
	if item.material == null or item.material == grayscale:
		item.material = grayscale if disabled else null
	elif item.material is ShaderMaterial:
		item.set_instance_shader_parameter(&"button_disabled", disabled)
