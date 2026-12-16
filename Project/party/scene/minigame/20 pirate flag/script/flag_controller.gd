#This script controls the RNG for the flag, and controls the states of the players and commander
class_name FlagController extends Node

@export var commander: FlagCommanderController
@export var player1: FlagPlayerController
@export var player2: FlagPlayerController
@export var player3: FlagPlayerController
@export var player4: FlagPlayerController
@export var camera_anim: AnimationPlayer
@export var sfx_whistle: GroupSfxPlayer

enum DIRECTION{
	UP,
	DOWN,
	LEFT,
	RIGHT,
	NONE
}

##The current flag sequence
var sequence: Array[DIRECTION]
##How many flag waves should we generate
var sequence_amt: int

var rng: RandomNumberGenerator

var p1Current: DIRECTION
var p2Current: DIRECTION
var p3Current: DIRECTION
var p4Current: DIRECTION

##The amount of flag waves to start
const STARTING_AMT: int = 4
##How many flag waves to add to a new sequence
const SEQUENCE_ADD: int = 2
##How many seconds can we give the players during their turn
const SEQUENCE_WAIT: float = 2

# Called when the node enters the scene tree for the first time.
func _ready() -> void:
	if !NetworkManager.is_hosting_game:
		return

	rng = RandomNumberGenerator.new()

	p1Current = DIRECTION.NONE
	p2Current = DIRECTION.NONE
	p3Current = DIRECTION.NONE
	p4Current = DIRECTION.NONE

	player1.playerState = FlagPlayerController.STATE.DEMO
	player2.playerState = FlagPlayerController.STATE.DEMO
	player3.playerState = FlagPlayerController.STATE.DEMO
	player4.playerState = FlagPlayerController.STATE.DEMO

	sequence_amt = STARTING_AMT
	create_sequence(sequence_amt)

	MinigameManager.instance.gameplay_started.connect(Callable(self, "play_sequence"))


# Called every frame. 'delta' is the elapsed time since the previous frame.
func _process(delta: float) -> void:
	pass

##Creates a flag sequence
func create_sequence(amt: int) -> void:
	sequence.clear()
	cpu_memory_clear()

	print("Generated Sequence: ")
	for i in range(amt):
		sequence.append(rng.randi_range(0,3)) #Generates a random direction
		cpu_memory_append(sequence[i])

		if i != 0:
			while sequence[i] == sequence[i - 1]: #Make sure the current direction isn't the same as the previous one
				sequence[i] = rng.randi_range(0,3) as DIRECTION
		print(str(sequence[i]))

	sequence_amt += SEQUENCE_ADD

func play_sequence() -> void:
	print("Playing Sequence")
	camera_anim.play("ZoomIn")

	set_player_state(FlagPlayerController.STATE.DEMO)

	await get_tree().create_timer(0.5).timeout
	
	for i in range(0, sequence.size()):
		play_flag_anim(sequence[i])
		await get_tree().create_timer(1).timeout

	await get_tree().create_timer(0.5).timeout
	camera_anim.play("ZoomOut")
	await get_tree().create_timer(0.5).timeout

	for i in range(0, sequence.size()):
		listen_sequence(sequence[i])
		await get_tree().create_timer(5).timeout
	
	create_sequence(sequence_amt)
	play_sequence()


func listen_sequence(dir: DIRECTION) -> void:
	sfx_whistle.play_in_group()
	set_player_state(FlagPlayerController.STATE.IDLE)
	await get_tree().create_timer(2).timeout
	check_player_input(dir)
	await get_tree().create_timer(3).timeout


func check_player_input(dir: DIRECTION):
	if p1Current == dir:
		player1.sequence_success()
	else:
		player1.sequence_fail()
		
	if p2Current == dir:
		player2.sequence_success()
	else:
		player2.sequence_fail()
	
	if p3Current == dir:
		player3.sequence_success()
	else:
		player3.sequence_fail()
	
	if p4Current == dir:
		player4.sequence_success()
	else:
		player4.sequence_fail()
	

	
func play_flag_anim(dir: DIRECTION) -> void:
	match dir:
		DIRECTION.UP:
			commander.flag_up()
		DIRECTION.DOWN:
			commander.flag_down()
		DIRECTION.LEFT:
			commander.flag_left()
		DIRECTION.RIGHT:
			commander.flag_right()

func set_player_flag(dir: DIRECTION, player_index: int):
	match player_index:
		0:
			p1Current = dir
		1:
			p2Current = dir
		2:
			p3Current = dir
		3:
			p4Current = dir

func is_player_flag_correct(dir: DIRECTION, player_index: int) -> bool:
	match player_index:
		0:
			if p1Current == dir:
				return true
		1:
			if p2Current == dir:
				return true
		2:
			if p3Current == dir:
				return true
		3:
			if p4Current == dir:
				return true
	return false

func set_player_state(state: FlagPlayerController.STATE):
	if player1.playerState != FlagPlayerController.STATE.DEAD:
		player1.playerState = state
	
	if player2.playerState != FlagPlayerController.STATE.DEAD:
		player2.playerState = state
	
	if player3.playerState != FlagPlayerController.STATE.DEAD:
		player3.playerState = state
	
	if player4.playerState != FlagPlayerController.STATE.DEAD:
		player4.playerState = state

func cpu_memory_append(dir: DIRECTION):
	player1.cpu_memory.append(dir)
	player2.cpu_memory.append(dir)
	player3.cpu_memory.append(dir)
	player4.cpu_memory.append(dir)

func cpu_memory_clear():
	player1.cpu_memory.clear()
	player2.cpu_memory.clear()
	player3.cpu_memory.clear()
	player4.cpu_memory.clear()