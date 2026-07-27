This is a Unity project containing a implementation for colliding objects against skinned meshes.

<h1><b>What is this and what it is not:</b></h1>
<b>The intent of this code is to detect and handle when an object clips into a skinned mesh</b><br><br>
<b>This code enables you:</b><br>
Detect when an object collides with an animated skinned mesh<br>
Detect when an animated skinned mesh collide with an object<br>
<br>
<b>This code does not help with:</b><br>
The consequences of such collisions.<br>
The exact collisions between moving triangles and objects. The results produced by this code should be slightly off the actual correct value because moving triangles are extremely hard to compute <br>

<h1><b>How it works (TLDR):</b></h1>
1: Skin the SkinnedMeshRenderer on the CPU<br>
2: Test collisions against it comparing to current and past frame<br>
2.a: Raycast against current mesh (Detects when the object moved into the mesh)<br>
2.b: Raycast against past frame mesh (Detects when the object moved into the mesh)<br>
2.c: Move the collider the same amount the triangle moved, then raycast towards original position (Detects when the mesh moved into the object)<br>

<h1><b>How it works (LONG):</b></h1>
1: Schedule the skinning to happen<br>
1.*1: This should happen after all IK calculations or anything that moves/animates the mesh for this frame<br>
2: Collect all ICollidableToTrack and raycast requests<br>
3: Compute the skinning and the collisions (Burst compiled)<br>
4: Report to ICollidableToTrack all collisions one at a time<br>
5: Report to ICollidableToTrack that all collisions have been reported and it can now process them<br>
EXPLANATION UNDER CONSTRUCTION


<h1><b>Installation:</b></h1>
Clone the repository and copy the contents of <b>_CodeToExtract/</b> anywhere in your project.
<b>_CodeTowTestOrShowcaseFreeToIgnore/</b> contains implementation examples.
