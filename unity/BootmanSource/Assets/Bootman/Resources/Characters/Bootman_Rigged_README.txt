THE BOOTMAN - FIRST-PASS BODY RIG

Actual 3D surface with armature and skin weights.
Generated from the approved full-body reference, then fitted and rigged in Blender 4.3.2.

Select Bootman_Rig, enter Pose Mode. Rotate the colored body bones (R).
Root moves the entire character. Fingers are in a separate hidden bone collection;
enable Fingers in Armature > Bone Collections.

Optional IK: select the rig in Object Mode, open Custom Properties, set the relevant
Arm_IK_L / Arm_IK_R / Leg_IK_L / Leg_IK_R from 0 to 1. Move the matching CTRL_
cube in Pose Mode (G), with POLE_ cubes setting the bend direction. Default is FK (0).

Actions: Bootman_Idle_Demo and Bootman_Wave_Demo, 30 fps, frames 1-90.
Use the Action Editor to select an action, then play the timeline.
Alt-G / Alt-R / Alt-S on selected bones clears a pose.

This is a first-pass generated model: fine likeness, fingers, topology, accessory
attachment and extreme poses need artist review. No facial expressions or lip-sync
controls, no cloth physics, no finished walk/run/install-boot animations.
The Blender rig is tested; Unity avatar/import is not verified.

FILES AND COMPATIBILITY
Open Bootman_Rigged.blend in Blender 4.3 or newer. Textures are packed in the file.
The exports folder contains a skinned FBX and GLB with the two demo actions.
Both exports were re-imported in Blender and checked for bone counts, animations,
model scale and actual arm-driven skin deformation. Unity itself was not run.
The Blender editing rig has 61 bones (52 deform bones plus 9 control/root bones).
Every surface vertex is weighted, with at most four deform-bone influences.
Model height is set to 1.85 m as a practical working scale.

QUICK START
1. Open the .blend file. The rig is selected in Pose Mode.
2. Click a colored body bone and press R to pose it.
3. For animation, change a panel to Dope Sheet, then Action Editor.
4. Pick Bootman_Idle_Demo or Bootman_Wave_Demo from the action dropdown.
5. Press Space to play, or insert your own Location/Rotation/Scale keyframes.
6. Read the START_HERE text inside the .blend for optional IK and finger controls.

PROVENANCE
Created 2026-12-08 from the user-approved Bootman full-body character image.
First-pass surface generation: Tripo H3.1 through Runway, 30 credits.
Mesh seams welded, skeleton manually fitted, skin weights normalized and cleaned,
body/finger controls and optional hand/foot IK added and tested in Blender 4.3.2.
