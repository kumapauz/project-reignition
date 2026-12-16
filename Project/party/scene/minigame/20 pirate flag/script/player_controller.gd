class_name FlagPlayerController extends PartyGameCharacterSpawner

@export var hand_attachment: BoneAttachment3D
@export var flag_controller: FlagController
@export var text_animator: AnimationPlayer
@export var score_label: Control
@export var camera: Camera3D

var rng: RandomNumberGenerator

enum STATE {
	DEMO,
	IDLE,
	WAVING,
	DEAD
}

const ANIM_LIST : PackedStringArray = [
	"fall",
]

var playerState: STATE

##Controls the flag movement
var flagBlend: Vector2
##How long should it take to complete a single flag wave
const FLAGWAVETIME: float = 0.15
##How should the label be positioned
const SCORE_OFFSET: Vector2 = Vector2(-80, -100)
const FALL_TRANSITION : StringName = "parameters/fall-transition/transition_request"


func on_spawn_finished() -> void:
	hand_attachment.reparent(character_animator.skeleton)
	score_label.position = camera.unproject_position(global_position) + SCORE_OFFSET
	initialize_animation_tree(get_anim_prefix(), ANIM_LIST)
	animation_tree.anim_player = character_animator.animator.get_path()
	flagBlend = Vector2.ZERO
	set_physics_process(true)
	rng = RandomNumberGenerator.new()

	cpu_memory.clear()
	cpu_current_state = CPU_STATE.IDLE
	set_cpu_memory_amt()
	
func process_animation() -> void:
	if playerState != STATE.DEAD:
		animation_tree.set("parameters/FlagBlend/blend_position", flagBlend)

func process_inputs() -> void:
	if !is_cpu():
		if playerState == STATE.IDLE:
			if Input.is_action_just_pressed("move_left%s" % get_input_suffix()):
				flag_left()
			elif Input.is_action_just_pressed("move_right%s" % get_input_suffix()):
				flag_right()
			elif Input.is_action_just_pressed("move_up%s" % get_input_suffix()):
				flag_up()
			elif Input.is_action_just_pressed("move_down%s" % get_input_suffix()):
				flag_down()


func _physics_process(delta: float) -> void:
	process_inputs()
	process_animation()
	
# Called every frame. 'delta' is the elapsed time since the previous frame.
func _process(delta: float) -> void:
	pass

func flag_left() -> void:
	print("flag left")
	var tween = get_tree().create_tween()
	tween.tween_property(self, "flagBlend", Vector2.LEFT,FLAGWAVETIME)
	playerState = STATE.WAVING
	flag_controller.set_player_flag(FlagController.DIRECTION.LEFT, player_index)



func flag_right() -> void:
	print("flag right")
	var tween = get_tree().create_tween()
	tween.tween_property(self, "flagBlend", Vector2.RIGHT,FLAGWAVETIME)
	playerState = STATE.WAVING
	flag_controller.set_player_flag(FlagController.DIRECTION.RIGHT, player_index)

func flag_up() -> void:
	print("flag up")
	var tween = get_tree().create_tween()
	tween.tween_property(self, "flagBlend", Vector2.UP,FLAGWAVETIME)
	playerState = STATE.WAVING
	flag_controller.set_player_flag(FlagController.DIRECTION.UP, player_index)

func flag_down() -> void:
	print("flag down")
	var tween = get_tree().create_tween()
	tween.tween_property(self, "flagBlend", Vector2.DOWN,FLAGWAVETIME)
	playerState = STATE.WAVING
	flag_controller.set_player_flag(FlagController.DIRECTION.DOWN, player_index)
	
func flag_return() -> void:
	var tween = get_tree().create_tween()
	tween.tween_property(self, "flagBlend", Vector2.ZERO,FLAGWAVETIME)
	flag_controller.set_player_flag(FlagController.DIRECTION.NONE, player_index)

func flag_fall() -> void:
	animation_tree.set(FALL_TRANSITION,"enabled")
	playerState = STATE.DEAD

func sequence_success() -> void:
	print("PLAYER SUCCESS")
	text_animator.play("success")
	await get_tree().create_timer(1).timeout
	flag_return()

func sequence_fail() -> void:
	print("PLAYER FAIL")
	text_animator.play("fail")
	flag_fall()


################
### CPU CODE ###
################

enum CPU_STATE{
	IDLE, ##The CPU is doing nothing
	LISTEN, ##The CPU is about to perform the flag wave
	WAVING ##The CPU is currently waving the flag
}

var cpu_current_state: CPU_STATE
##An array that holds the cpu's current memorized flag directions
var cpu_memory: Array[FlagController.DIRECTION]
##How much can the CPU memorize? Amount changes per difficulty
var cpu_memory_amt: int
##The current spot in the CPU's memory
var cpu_memory_place: int

##A chance (out of 10) that the CPU correctly guesses the next direction, after exhausting their memory limit
const CPU_MEMORY_CHANCE_EASY: int = 3
const CPU_MEMORY_CHANCE_NORMAL: int = 4
const CPU_MEMORY_CHANCE_HARD: int = 5
const CPU_MEMORY_CHANCE_EXTREME: int = 6

func set_cpu_memory_amt():
	match get_cpu_difficulty():
		PlayerData.CPU_DIFFICULTY_ENUM.EASY:
			cpu_memory_amt = 3
		PlayerData.CPU_DIFFICULTY_ENUM.NORMAL:
			cpu_memory_amt = 5
		PlayerData.CPU_DIFFICULTY_ENUM.HARD:
			cpu_memory_amt = 6
		PlayerData.CPU_DIFFICULTY_ENUM.EXTREME:
			cpu_memory_amt = 8

##Gets a random direction, used when the CPU can't remember the next direction
#func get_random_dir():



