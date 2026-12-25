# ReFit Design

## Boundaries

`orbiters.refit` contains geometry, staging, settings and result data, with no UnityEditor dependency.
`ReFitEngine.Prepare` and `Bake` run on Unity's main thread. `ComputeGeometry` operates on captured arrays and
immutable surface indices; the coroutine runs it on a worker. Do not call the whole engine on a worker thread.
Armature planning is in the `ReFitEngine.Armature` partial; it resolves Unity transforms during preparation.
The split does not introduce a second engine or alternate algorithm.

`orbiters.refit.Editor` owns undo, output assets, snapshots and UI. `ReFitService` is the public facade.
`ReFitXRayIntegration` registers the projection and welded-group toggles of `ReFitGizmoIntegration` with the
Toolkit's Avatar Gizmos toolbar. MCB's optional reflection/authentication bridge is centralized
in `MCBIntegrationService`, not repeated in commission UI code.

## Staging and Correspondence

1. Clone source, target and accessory into a hidden, disposable stage. Preserve authored body poses rather
   than driving every humanoid into zero muscles. Exclude nested garment copies from target body/bone
   discovery. Resolve externally referenced clothing bones onto the stage.
2. Compare bodies with body blendshapes disabled, except those the clothing sets while it is worn
   (`ReFitRequest.wornBodyShapes`: an outfit toggle hiding fluff or shrinking the skin under it), and on the target the
   shapes the clothing does not follow, at their weight (`ReFitWornShapes.AsShown`: a custom base's hidden collar fluff,
   its face), and, fitting clothing from another body, the followed shapes it shows (see "Shapes the target shows"); other
   followed shapes are fitted at zero and transferred. The target identity includes those. The editor service
   reads them from the clothing's own VRCFury toggles (the toggle turning the part on, its blendshape actions on the body
   or on every renderer) and Modular Avatar Shape Changers, without referencing either package; both bodies are
   captured with them, and the target identity includes them. The whole stage is scaled once so that its target is of a
   person's size (`PoseNormalizer.PersonLength`: 1.5 m from hips to head and down a leg to the foot; a body without
   these bones may be a piece of one, and is only brought down to 2.1 m if taller): every length in this document and in `ReFitSettings` is one on such a body, and a small or a tall avatar is
   fitted as one of ordinary height, up to the scale. What a refit writes is in the clothing's or a bone's own space, which
   the scale leaves alone; reports give lengths on the avatar (`ReFitReport.Metres`). Scale the source side by body surface height; hips/head
   and hand-span landmarks are fallbacks when body bounds are unavailable. Clothing in the target's space whose weighted
   bones stand on the source's bones of their name (within 1 cm on average) was lined up with the source as it stands, as
   My Avatar puts an outfit on the original base's armature over the avatar: the source keeps its size and place. Scaled
   to the target's bounds (a custom base's ears and feathers enlarge them), the source left the clothing above it, and the
   fit carried that onto the target: the FishingOutfit rose 7 cm on the Ultirex. Align avatar roots, not hips
   or surface centers: their relative offsets can be intentional edits.
3. For a standalone source-space garment, evaluate source-joint snapping. An inserted/displaced accessory
   joint can make this worse despite correct name matching. Sample up to 512 vertices before/after snapping;
   if both mean and P95 body distance worsen by more than 1 mm, restore the garment's scene pose. Log both
   measurements. Then bake the staged skin pose into an owned default-pose mesh. Target-space garments are
   not independently snapped onto the source.
4. `MeshSnapshot` captures evaluated vertices, skin matrices, topology, welding groups and adjacency.
   Welding joins vertices at the same mesh position, and vertices on open edges within 0.1 mm of each other in the world:
   a seam the modelling tool split a hair apart otherwise opens once its sides move differently. Closed pieces touching
   (a chain's links) stay apart. The primary comparison uses
   default body surfaces. Each requested target frame is captured separately.
   A snapshot (`MeshSnapshot`) has sound weights (none on a missing bone, adding up to 1) and the triangles of every submesh (quads
   split, lines and points left out; corners in the order that faces outwards, also under a negative scale). Meshes and shapes with positions that are no numbers are refused or skipped before any
   search meets them; a shape that fails later costs only itself.
5. `SurfaceBindingSolver` binds welded clothing groups to source/target triangles using barycentric coordinates,
   distance falloff, normal and bone-region filtering. Relaxed correspondence is recorded in diagnostics.
   A clothing face turned towards the skin it covers (a lining, the inside of a strap) keeps that skin unless a
   face turned its way is about as close. Regions are bands: a triangle belongs to every region with a quarter of
   its skin weight; across bodies a limb's clothing also accepts torso skin, never another limb's. Source points
   map to the target (`ChainPoint`) by nearest point where the bodies overlap within 1 cm, otherwise along the
   source normal onto faces turned the same way, unless that is over three times the nearest distance plus 2 cm.
   Bindings are reused across requested shapes; skin weights are matched on their own (Skin weights, below).
6. Between two bodies `ReFitBodyRegistration` lays the source body onto the target as one surface
   before any clothing point is matched. It starts where the skeletons put the source skin: each humanoid joint carried
   onto its counterpart, its segment turned onto the target's and scaled by their length ratio (half to double), each
   vertex blended through its skinning; the start is kept only when it brings the source at least 2 mm closer to the
   target on average. Welded source vertices are then pulled to target skin turned their way, of a compatible region
   (along the normal when that is at most 1.5 times the nearest distance plus 5 mm), weighted by normal agreement and
   distance, while a graph-Laplacian keeps the move smooth. Ten passes go from stiff (proportions) to loose (shape), each
   solved by Jacobi-preconditioned conjugate gradients per axis from the previous move, in two cycles each opened by a
   coarse correction (the same energy over moves constant on the skin connected within each 3 cm cube, solved first: the diagonal
   preconditioner barely moves what changes over the whole body, and the iteration cap used to leave it where it was);
   skin enclosed in another part has no data term. Source points then map to the registered point pressed onto the nearest target skin along its
   normal. Neighbouring clothing points keep neighbouring counterparts, where independent nearest points jump into
   creases and onto fluff. On the Novabeast to Ultinova bodies the registered source lies on the target within 1 mm
   (95 %), on the Hypernova within 15 mm (its larger fluff has no source counterpart).
   Registered points are trusted by how near they lie to the target skin (`ReFitClothFit` below), also between bodies far
   from each other (hips twice the base's). Two copies of one body are not laid onto each other: every point is its own, and
   clothing on them is fitted anew only to cover the body or over the shapes it shows.
   Bodies laid onto each other are kept (three in memory, twelve in the project's `Library/ReFit`, keyed by every input and
   the algorithm's revision): refitting several pieces between the same bodies, or again in a later session, lays them once.

## Deformation and Skinning

`ReFitClothFit` fits the clothing as one elastic surface. There is no other way: a refit between two bodies always lays them
onto each other, clothing already on its body is left where it lies (`ReFitClothFit.Rest`) unless it is to cover that
body or the shapes it shows, or to sit closer or looser (Tightness), and shapes are draped by the same fit in either case.

- **Motion.** Each welded group takes the registered motion of the source skin around it: skin turned towards it, of a
  compatible region, within its distance to the skin plus 2.5 spreads (a spread is 1.5 cm or 0.3 of that distance,
  whichever is larger; 15 cm at most), weighted down from the nearest; skin the authored fabric covers drives it, other
  skin only where none is under it. Pieces smaller than 3 cm (a chain's links, a button) move rigidly: the turn and
  move closest to their groups' motions (`RigidFit`, Horn's unit quaternions), the turn at most 30 degrees.
- **Follow, give way far, settle close.** The clothing first takes the motion asked of it, bending over 3 cm; what a solve
  leaves out is asked of it again, twice, so it neither stands off a slimmer limb nor lags behind a shape. Eight rounds with
  the contacts then find where it gives way as a whole, its bending spread over 8 cm. In the rounds after, over 3 cm (1.4 cm
  where the fabric itself is finer), it goes half the way back to the motion it took first, as far as the contacts let it.
  Fabric over skin that holds nothing (around a tail the source has not) goes back only while it stays 3 mm clear of it, and
  a contact still lacking more than 1.4 cm by then is skin at odds with other skin and is let go.
- **The elastic clothing** (`ReFitElasticCloth`). The fit is the displacement of least energy: bending (squared cotangent
  Laplacian of the displacement, over about 3 cm) and stretching, each group's wish for its motion, ties, contacts. Only
  the displacement is smoothed, so authored wrinkles stay, and a contact lifts the fabric around it without a crease or a
  spike. A wish counts less the farther the fabric is from the skin, the less alike the motions of the skin around it
  (an armpit), the more it differs from its neighbours' wishes, and the farther its skin was laid from the target: there
  the fabric follows the fabric around it. Separate pieces and linings within 1.2 cm of other fabric are tied to it
  (buttons, belts), and pieces hanging farther off it (a lace) to the fabric between them and the skin, less the farther. Conjugate gradients with a 3x3 block per group, Burst, one thread, strict floating point: the same
  bits every time.
- **Coverage.** A target vertex is covered where its counterpart on the source (the registered source within 1.2 cm,
  facing the same way; for main skin farther away, the registered source met along its normal, 40 cm inward or 5 cm
  outward) was under the authored fabric: fabric turned the same way met straight out of the skin, or along two of four
  rays tilted 26 degrees (folds the fabric bridges). Skin past a hem is never covered, nor skin inside the body (the first
  surface met straight and tilted out of it is met from behind: the closed end of a neck, parts shrunk away), nor fluff the
  source lacks. A part of the target's body at least 5 cm thick that the source lacks (a larger chest), or whose
  counterpart was only met along its normal (hips twice the source's), is: the fabric is first moved out of it along the
  fabric's own way out, up to 40 cm, where that skin is the first the way out meets, turned no more than 60 degrees from it
  (past other skin it goes through the other thigh), and may slide by .7 of that more.
- **Parts of the body lie on one side of the fabric.** A separate part of the body's skin (a tuft, a feather card, a horn) lies
  wholly over the fabric or wholly under it, as the clothing was made over the source's (`PieceSkin`, `FollowSkin`): cut in
  two by it, tips came through on their own. Where it lies over, the fabric passes in the room there is above the body's own
  skin. The clothing's small details (a button, a drawstring) do not decide it.
- **Tightness** (`ReFitSettings.tightness`, set by the window's Fit choice, My Avatar and MCB). At .5 nothing is changed: the room
  as made. The fabric's wish is otherwise moved along the way out of its skin (`Tighten`): towards 1 it gives up a share of the
  room it has over its least, r less 2 cm · (1 - e^(-.85 r / 2 cm)) at 1, so fabric with more room keeps more and what lay over other
  fabric still does; towards 0 it takes 8 mm more, between two thighs no more than its share of the way across. The change is
  evened out over the fabric, and fabric over no skin goes with the fabric around it, so hems, sleeves and folds keep their shape.
  Made tighter, the contacts may also let it as near as the least room. Clothing on its own body is only fitted anew for it when it is not .5;
  shapes added to clothing keep the room it has.
- **Contacts.** Points of the fabric (groups and triangle centres) are held over the covered skin (clothing made for the body:
  over all its matched skin, as thin links and hems cover none of what they rest on), and covered skin under
  the fabric that covered it, by the room they had as made over any skin in the open (0.6 to 3 mm; less, or negative, where
  the clothing was made closer: a strap pressing in keeps what it had). They only push. Up to 14 rounds find the contacts
  where the fabric lies and solve three times with those wanting, stiffening over the first eight; they stop once no more than
  0.05 % of the points want more than 1 mm (one to three rounds for clothing made for the body). Skin held in one round stays watched
  in the next, and where skin presses on skin (thighs, buttocks) and not all can be met, the round lacking the least is kept. A contact is only with its own skin and fabric: within
  3 cm (and the slide) of the skin it was made over, of the same limb or the torso, and asking for no more than the motion
  of its skin, what it lacked as made and 4 mm. More is another limb, a mane, another layer.
- **Short tips.** What still sticks out of the fit in small islands with the fabric closed around them (up to 3 cm high and 50 cm2
  wide: the tips of short fur) goes under it in a second drape, held out along the fabric's own way out: along the sides of a
  spike it was pushed aside, and specks stayed. Longer fur comes through in one piece. Of a part lying over the fabric (chest fur
  that comes out at the neckline) the low tips standing in the fabric go under it as well, joined to more of the part by skin
  less than 2 mm out or not; a small part lying on the fabric as a whole stays over it. For clothing resized onto the source only those parts are looked at: the islands of the body itself
  are skin between the legs and under pockets; going over them bunched the crotch and opened the pockets.
- **What is left is said.** Covered skin more than 3 mm through its own fabric after the last drape of the fit, or of a shape, is
  the warning `cloth-fit-limited`, with the distance to the fabric at the deepest place. Skin without fabric, past a hem or
  facing other skin (a hollow in the body), or on the inner side of the fabric (a thigh a shape pushes into the other) is not
  counted.
- **Clothing made for another body** and resized onto the source (told apart as below), or moved by the pose snapping (3 cm
  on average), is fitted twice: around the source first, with 2 mm of room everywhere, then from there onto the target as
  if made for it. Around the source nothing under the skin was meant: each point goes out along the fabric's own way out
  (its smoothed normal) to the skin met there within 6.5 cm (a hand's thickness more is another limb's), not to the
  nearest skin, which past the middle of an arm is the far side's; skin through the fabric counts as covered farther
  than 1 cm from a hem. Fabric over no skin known follows the fabric around it. On the target it keeps more room over the
  legs, which bend the most: what it has over the loosest quarter of them, 2 to 10 mm (trousers do, stockings do not).
- **Shapes.** Body shapes are solved the same way from the fitted clothing, with the same system: its groups take the shape
  motion of the target skin under them, and the contacts hold the room of the fit over the shaped body. Where the skin comes
  out past the fabric's own motion it is given more of the room it had (1.5 mm and a fifth of the difference, up to 8 mm), so a
  narrow peak stays under coarse fabric at any weight, and shapes added up stay apart. What the fit left is kept, not corrected
  again by every shape.

**Shapes the target shows.** Clothing fitted from another body is fitted on the target with the followed shapes it
shows (an MCB custom base's muscles, at 100 by default), so what shows by default is the fit itself, not a fit at zero
plus each shape's drape (each shape corrects only what it adds). A shape counts as
shown from 10 % of its frame (`ReFitWornShapes.Shown`, as Unity applies it at the body's weight); below that, for shapes
of several frames (each frame is draped on its own), shapes the clothing sets while worn and clothing on its own body (its
source is the target, without the shapes), the shape is fitted at zero as before (clothing given shapes alone: below).
The target is captured both ways (as shown, and without the shown shapes, its own enclosed skin left out).
- The source is laid onto the target without the shown shapes, the bodies alike, then carried by them: each registered
  point moves as the skin nearest to it (`ReFitBodyRegistration.Carried`). Laid straight onto the Ultinova's muscles, it
  reached too little of them, and the Classy pants could not be fitted by it.
- Each shown shape's clothing frame is the drape taking it away: the body moved by minus the share of the frame it shows,
  the fabric draped from the fit over that body, and the clothing's motion divided by minus the share. Shapes the target
  does not show are draped adding them, from that fit.
- The refit shape gives back what those frames show (`GiveBackShown`): the refit with the shapes at the body's weights is
  the fit, and the refit alone is the clothing draped back without them. The drape taking a shape away only pushes, so
  fabric the shape pushed out stays out where the skin allows: without its muscles the clothing stands a little looser
  than a fit made there (where nothing was pushed, the refit alone is the fit at zero).
- Garments worn under it are captured with their own versions of the shown shapes at the body's weight and take them away
  with it.
- The thighs are spread for the coverage by how they meet without the shapes: spread for the muscled Ultipaw and Ultinova,
  the FishingOutfit shorts (skinned to the hips down the thighs) stayed where the spread thighs were and they came back
  through them (Ultipaw: 197 vertices under the body instead of 22).

**Clothing given shapes alone** (no refit shape) was made either over a followed shape the target shows (a custom base's
muscles at 100) or before the body was shaped (made on the base, a slider moved afterwards). Fitted at zero, the first
got the shape a second time; fitted as shown, the second would keep clipping. ReFit tells them apart
(`ReFitWornShapes.MadeWithShown`) on the clothing points within 5 cm of the skin whose skin the shape moves by 1 mm or
more along its normal (8 at least), from each point's gap over the body as shown and over the body without the shape:
- Clothing is not made into the body it was made on: when more than 5 % more of those points lie over 2 mm in one body
  than in the other, it was made on the other.
- Otherwise (loose clothing, or clipping as much either way) it was made on the body it lies nearer (median gap). A
  wrong guess there is the mild one: taken for made with the shape, the clothing stays as authored at the body's weight.
- A per-point vote against the clothing's gap where the shape moves nothing was tried first: on the FishingOutfit shirt
  fitted over the Ultipaw's muscles (17 mm over them), that gap came from 41 points at the collar and hems 35 mm off,
  and the shirt was taken for made without the muscles.

`ReFitRequest.madeWithShapes` says it instead (Haï's Starmesh calls it Inverse: a costume made for a bigger chest worn on
a flat body), and shapes its ReFit metadata says a refit already follows are fitted at zero (that refit shape gives them
back).
- Made with a shape, the clothing is bound to the target as it shows, and the shape's clothing frame is the drape taking
  it away, as above. With no refit shape to give it back, the clothing's own mesh does (`GiveBackShownToRest`): its
  vertices move by minus the shown share of that frame and its normals and tangents turn with them, so at the body's
  weight the clothing is the authored mesh exactly and at zero it is the drape without the shape.
- Made without it, or moved too little to tell, the shape is fitted at zero and added from there, as before.

**Normals and tangents.** The refit and each shape turn the clothing's authored normals and tangents with the surface
(`SurfaceDeltas`): per vertex, the rotation from the position-welded smooth normal before the frame to the one after it,
a stacked frame first turning the authored normal by what lies under it. Hard edges, custom normals and normal-mapped
tangents keep their look, and a vertex whose welded normal does not change gets no delta, so shapes stay sparse. Baking the pose
(`BakeCurrentSkinPoseAsDefault`) does the same: bones brought to another body's joints move apart as well as turn, which slopes the
fabric between them, and skinned normals only turn with the bones (a hoodie's shoulders looked cut open in 0.8.5 and before). Until
0.7.3 every normal became the welded smooth normal at full weight (hard edges rounded, a normal delta on every vertex of
a shape given to clothing alone) and tangents were left as authored.

With the different-base coverage asked for, clothing made for another body than the source (resized onto it by My Avatar
or by hand) is told apart from clothing made for it: more than 10 % of the clothing within 10 cm of the source skin lay
over 5 mm under it as authored (next to none for clothing made for that body, from 14 % to 66 % for the Rexouium
FishingOutfit on the Masculine Canine or the Novabeast): it goes around the source before the fit. The garments worn under
it have the last word (`CoverLayers`), also in its shapes. A caller
that knows the clothing was resized from another body says so (`ReFitSettings.madeForAnotherBody`: My Avatar, through
Orbiters Toolkit's `RefitJob.MadeForAnotherBody`, for clothing resized onto the avatar and not made for its original
base), and the share is not asked: the FashionSuit's trousers, made for the Vulper, lay under the Masculine Canine only
at the calves (4 %), the Rexouium FishingOutfit under the Ultirex's original, which it was made for, as much (4.4 %). Clothing
refitted on one body (source and target are the same) goes around it as well: there is nothing else to ask of it.

Keeping the clothing's armature, the different-base coverage spreads both thighs by 20 degrees on the staged copies
(the clothing's own thigh bones with them) so fabric can be pushed between thighs that touch, and returns the fit through
the clothing's skinning. It does so only when the target's thighs meet (16 points of one thigh's skin within 1 cm of the
other's, facing it; one mesh point gathering both halves of the crotch does not count): clothing skinned to the hips
down the thighs stays where the spread thighs were, and they come back through it.
With the different-base coverage, skin enclosed in another part of the target (`MeshSnapshot.HideEnclosedSkin`: out of
it, the first surface met faces the same way, and from halfway out every way along the skin leaves through a surface
too, so a single-sided fluff card encloses nothing) is left out of every target query.

**Garments worn under it** (`ReFitSurfaceCoverage`). The fit knows the body; a jacket must also lie over the shirt already
fitted. Fabric of the garment that lay over the inner one as made is moved out of it where it came under, by the least room,
the fabric giving way as one elastic surface as in the fit (`ReFitElasticCloth`, more taut: loose, a collar's edge past
the last contact stood out from it). A contact pushes along the fabric's own face, for no more than what was lacking at first
and 4 mm: along the inner garment's way out it threw tilted hems several times that far. A point more than 6 cm inside the inner garment stands in an opening of it (a collar in
a neck), not under its fabric. Closed rings (`ReFitTubeField`, which only finds them) and, of clothing made
for another body, the separate pieces up to an eighth of the garment (a belt, its loops and buckle) follow the fabric under
each part of them. A fit made with the coverage records it, and shapes added to it later are draped the same way. Of
clothing made for another body, fabric of one leg or arm (the limb of the source it lay over as made, away from its
hems) is never pushed out over the other limb's skin: the muscled Ultinova's thighs meet and squeeze the inner panel of
one leg of the FishingOutfit shorts into the other thigh, and pushed out over that thigh it wrapped around it. There the
shoulders (clavicles) belong to the torso and the arms start at the upper arms, where a sleeve does: fabric over a
shoulder is a strap or a sleeve's cap.

World-space deformation becomes mesh-local pre-skin deltas. Keeping the original rig requires inverse skin
conversion; replacing it uses planned bindposes and a target-space basis. This is not an exact surface-fitting
guarantee: sparse garment polygons, ambiguous projections and correction caps remain observable limitations.
Signed clearance and triangle/edge checks complement point-distance tests.

The armature is kept, whatever `replaceArmature` asks, when it already is the target's skeleton as the clothing is
worn: every weighted clothing bone stands within 2 mm and 2 degrees of the target bone of its name or humanoid role
(clothing-only chains under a matched bone excepted). Novabeast clothing on the Ultinova or the Hypernova keeps its
armature and its outfit's links.

Replacement builds one clothing skeleton from the clothing's required bone set. Matched transforms use target
bone information; clothing-only hood, string and other extra chains remain attached to mapped parents.
Clothing worn under the avatar has bones named like the avatar's: its own copy, and armatures of other clothing beside the
avatar's, are never matched. Of several bones of one name the Animator's humanoid bone counts.
Missing downstream deformation bones are not imported wholesale. Leaf visualization helpers use the nearest
appropriate target child (shin after thigh, wrist after forearm), with original-clothing fallback; helpers are
not added to the renderer's deforming bone list.

### Bent joints

Weights alone do not keep the skin covered while a joint bends, so the fitted clothing is looked at on the bent wearer and moved
**at rest** where skin shows (`BendingCover`, `ReFitEngine.CoverBending`). The wearer takes two poses from its humanoid joints
(all joints far bent, the shins under the wearer and the back leant forwards 20 degrees, as in a crouch with the feet on the
ground; legs apart with the arms forwards;
half-bent joints and steps added time and nothing to see), the clothing
follows with the weights it gets where it lies, and each triangle of skin that was covered at rest is looked at: bare when no
fabric is met straight out of it and it is seen from at least three of nine directions past the body and the clothing. Skin
pressed to other skin is not. Three things bare skin:

- **A hollow the fabric spans.** Behind the knee of a digitigrade leg clothing hangs over a deep crease with centimetres of air.
  Bent, the skin deep in it gets ahead of the fabric, whatever its weights. Skin of one limb alone with more than 8 mm of room,
  beside a wall of the same limb (within 10 cm: a hollow; the front of loose shorts is none), with the fabric found beneath it
  in the deepest pose, draws fabric less than 4 cm off in to 4 mm. Fabric within 12 cm of where it ends is not drawn: nothing past
  it holds it there, and a hem or waistband keeps its line. It ends at an open edge, or where it turns over (a hem modelled as a
  fold). Skin seen through the opening of a loose leg has no fabric beneath it, and is left.
- **Limbs that pass through each other at rest.** Fabric between thick thighs lies inside the skin of both until they part. Skin
  inside another limb (not inside fur of its own) with fabric up to 4 cm beneath it, bare in a pose, raises that fabric out of
  its own limb, into the other; at a hem 6 mm at most.
- **Skin that rounds under coarse fabric** (a seat over raised thighs) comes a millimetre or two through the middle of its
  triangles: the fabric is raised there, 6 mm at most, but not at a corner that is through the skin at rest already.

What the bare skin asks is a set of contacts on the same elastic clothing as the fit (reach 3 cm), so the fabric around gives
way with it and a button or a lining comes along; the two legs of trousers touch too, but part in a pose, and are not held
together. A corner of a wide triangle moves at most 1.3 times what is asked of it; what lay over the skin at rest stays over it.
Three rounds of looking and moving; skin still bare asks sixteen times as strongly.

After the first round the fabric is weighed anew, and then no more, so the later rounds look at it bent as it will be: drawn in, it
takes the weights of the skin it lies on; raised, it keeps those of where it lay, for out of its own limb it would take the
other's. Drawn into a hollow it may still lie millimetres under the skin when bent. That skin then asks it out by what shows and
3 mm, along the way at rest that the fabric's own bones turn into the skin's bent normal (at a far bent knee the skin's normal at
rest points elsewhere). Skin keeps both of its requests, in and out: with only the last one, fabric drawn in sprang back out.

The report says how much was bare, moved and left (`bending-covered`), skin that shows where nothing may be moved included, or
why the clothing was not looked at (`bending-not-covered`: it keeps its own weights, or it is left as it lies on its own body).

It is kept cheap: the weights are made once when nothing is moved, else twice; only skin worn at rest is looked at; most of it is still
under the triangle of fabric that covered it, which takes no search; a pose where nothing shows is done after one look; the bent
surfaces reuse the trees of the ones at rest, refitted, the body's only when something may show.

### Skin weights

Fabric keeps its distance to the skin in every pose when it is weighted as the skin under it. The weights a creator gave it
are those of the body it was made for (the hips' far down the thighs, a knee elsewhere), so the clothing takes those of the
target's skin (`WeightTransfer`, `transferWeights`), on the target's bones when the armature is replaced and on its own when
it is kept: its bones follow the avatar's through the outfit's links, so each stands for the target bone of its name or
humanoid role (`DescribeWearer`). The copy of the clothing the avatar already wears is left out of that search: a skirt or hood
bone would find itself there. Clothing hanging on the source avatar's own bones keeps its weights.

- Each point of the clothing as fitted reads the nearest skin that faces it, within twice the distance of the nearest skin
  plus 2 cm. Where no skin does (a lining) it reads the nearest, which then counts a tenth.
- Fabric with more than a tenth of its weight on a limb never reads another limb's skin (skin with half of its weight there):
  between thighs that touch, the nearest skin is often the other leg's, and a leg of shorts stuck to it when they spread.
- Loose cloth keeps the weights it was made with: from 5 cm off the body, wholly at 10 cm; over a limb it does not go
  around, from 2 cm, wholly at 6 cm. A piece goes around a limb when its points leave no gap of 90 degrees around the limb's
  bone: a trouser leg does and stays on the leg however wide, a jacket's hem or a skirt's panel over the thigh does not.
- The result is evened out over the fabric (`WeightDiffusion`): per bone, the x that minimises the sum of
  w (x - given)² + xᵀLx, with L the cotangent Laplacian and w = trust · area / length². The length is the distance to the
  skin (4 mm to 3 cm): tight fabric keeps the skin's weights, fabric standing off changes no faster than its distance.
  Open edges and loose cloth hold what they were given (4 mm): evened out, each side of a fly or a slit leans to its own side
  and they part. Values stay between those given and keep their sum.
- The share a point has on bones of the clothing only (skirt or hood physics) is kept (`keepExtraBoneVertices`).
- A piece its creator weighted alike all over (a button, a buckle) moves as one: as the fabric within 1.5 cm of it, else as made.

Only bones the clothing is weighted to receive body weights: an armature exported whole lists
the base's fluff, tail and ear bones, and their body weights would make the clothing swing with their physics; the
body's weight on them goes to their nearest weighted ancestor.

## After the Fit (VRChat avatar projects)

The ReFit window's result page checks each refitted piece in motion, offers a body shrink, a push-out brush and kept fits.

- **In motion** (`ReFitMotionCheck`). A hidden copy of the avatar (Orbiters Toolkit's `HiddenAvatarCopy`) is posed ten
  ways: arms up, forward, down, twisted left and right, a step on either leg, a crouch, elbows at the sides and forward,
  each bone aimed in the avatar's frame. Clothing follows as the build will make it (`AttachmentFollow`: VRCFury Armature
  Links, My Avatar attachments, the bone matcher for unlinked armatures). A body vertex is covered where fabric facing
  the same way lies over it within 5 cm, straight out of it, and it is under that fabric at rest; skin already through at
  rest (a part enclosed in a pouch, fluff) is not covered. In each pose a covered vertex is measured against the fabric
  of its patch only (the fabric within 4 cm of where it was, turned within 60 degrees), so it never jumps to another
  fold or layer. The check takes 0.2 to 0.4 s per piece and runs as the result shows, one piece per frame.
- **Body shrink.** On request the covered skin that comes through moves straight in (against its normal) by its depth
  and 3 mm, at most 3 cm and never closer than 1 mm to its bone. Six rounds: a move that takes a vertex through the
  fabric in another pose is tried at half its length in the next round. Kept, it is recorded with the refit
  (`OrbitersRefit.bodyShrinkVertices`, mesh-space offsets) and Orbiters Toolkit's build adds it to the body as a
  blendshape that every animation showing or hiding the clothing sets too (`RefitShrinkBuild`). A new fit drops it.
- **Push out** (`ReFitClipFixTool`). A Scene view brush: fabric under it lying inside the body or closer than the room
  asked moves out along the body's distance field, most at the brush's centre, shared with its neighbours so no spike is
  made, into the piece's rest shape through each vertex's skinning, with Undo. The field (`ReFitBodyField`) is a signed
  distance grid over the piece (4 million cells at most) whose inside and outside come from a flood of the air from the
  grid's border, not from the nearest triangle's normal: skin sheets inside the body do not make the air around them
  inside. It is built on a worker thread (about 3 s for a sweater); the brush shows at once and pushes once it is there.
  Sealing (closing gaps narrower than a few cells, so air in a crease counts as inside, with its distance the way out of
  the crease) is available but off: tight trousers wrap each thigh, and a sealed gap between them would push the
  inner-leg fabric out of it.
- **Kept fits** (`OrbitersRefit.keptFits`). A fit kept by name stays when the piece is refitted again; using a kept fit
  puts the renderer back as that fit left it (mesh, bones, pose) and keeps the current one. Orbiters Toolkit's build
  turns every kept fit other than the worn one into a blendshape of (a copy of) the worn mesh and adds VRCFury toggles,
  one at a time, under the avatar menu's "Fits/piece" (`RefitKeptFitsBuild`, before VRCFury builds the menu). Fits kept
  for another custom base are dropped with it.

## Ownership and Application

Request settings and shape names are copied at invocation; Unity object references are not deep-copied until
staging. Validation and service preflight are read-only. Coroutine input stamps include transforms/renderers,
metadata and native mesh dirty revisions, rejecting concurrent input edits before application.

The stage owns pose-baked temporary meshes until it transfers one to the engine. The engine releases its
template on success, failure or coroutine disposal. A direct engine caller owns the computation's output mesh,
including any partially baked mesh on failure. The editor service disposes failed output automatically.
Cancellation is cooperative between geometry phases. Dispose abandoned coroutines rather than discarding
enumerators. No scene transaction remains open while waiting for the worker.

After computation the service opens a short synchronous Undo group, captures debug stages, applies the mesh
and skeleton, then saves the mesh. Failed application restores scene state and removes only assets created by that
operation.

Prefabs stay packed. The rebuilt armature is added to the clothing (a prefab instance accepts added objects); stale
objects a prefab instance owns are hidden instead of removed (Restore shows them again); the clothing is moved under
the avatar only when that moves a prefab root or an object outside any prefab. The outfit's other parts keep their own
bones: rebinding serialized references never touches another `SkinnedMeshRenderer`, whose bindposes belong to its old
bones (rebound, it bent wherever the skeletons differ). A VRCFury Armature Link merging an armature other parts still
use stays theirs, and the rebuilt armature gets its own copy of the link; one merging only the refitted part's old
armature is pointed at the rebuilt one. Links merging another part's armature are left alone. The final hierarchy check
accepts an armature the other parts are skinned to. Optional prefab saving can warn
while leaving a valid mesh result. Successful scene undo does not delete saved files.
Core application never selects or pings objects; UI selection is an explicit user action.

## Cache Provenance

Cached target bindings/deltas carry content identities, not just shape names or vertex counts. Identities cover
vertices, topology, normals, skin weights, bindposes, bone names/poses, garment shape content/base-affecting
sliders, target frame deltas and relevant geometry settings. Output-only settings are excluded. Data without
matching provenance is recomputed, not silently treated as valid. This is cache validation, not cryptographic
integrity checking.

## Performance Policy

- Reuse source and target BVHs per operation. A snapshot keeps its hierarchy (`MeshSnapshot.Index`, rebuilt only when its
  vertex array or hidden triangles change), so every stage reading a body reads the same one.
- Treat shape frames as sparse. A frame moving no body vertex (nor a vertex of a garment worn under it) within the reach of
  any stage of the clothing's bounds (65 cm at least: bindings, the fit's motion samples and its way out of a grown part) leaves the clothing as fitted, with no delta at all: a viseme on trousers costs nothing. Before, such a frame
  ran every pass. A body moved by a frame takes its hierarchies from the rest body's, refitted along the triangles the frame moves
  (`MeshSnapshot.MovedFrom`, `SurfaceBvh.Clone`, `RefitTriangles`), as does the cloth fit's covered skin.
- Keep what is derived from a body across refits (`ReFitBodyCache`): each run stages and captures its bodies anew, and
  a captured body with the same positions, normals and triangles as one an earlier run read (the outfit's other pieces, a
  refit run again) takes that run's enclosed skin, hierarchies and main surface. Three bodies are kept, six while a batch
  runs (`ReFitService.BeginBatch`, `ExecuteBatchCoroutine`; Orbiters Toolkit's runner holds one around an outfit).
- Query in parallel, sum in order: bit for bit what one thread did. The binder asks one traversal for the filtered query and
  every fallback (`SurfaceBvh.ClosestPoints`: the nearest triangle of each acceptance class), instead of up to four
  traversals with a delegate filter each.
- Sort BVH subranges in place and use a bounded query-local stack, avoiding per-query allocations and
  shared mutable query state.
- Share bindings, captured body data and staging across a multi-shape request. Keep verified arithmetic and
  projection order. A bounds-only BVH refit drifted the output while ties broke by the tree's layout (below); since
  ties break by triangle index, a refitted hierarchy answers exactly as a rebuilt one.
- Emit phase timings and compare geometry against an independently recorded baseline. Native/GPU backends
  are not included: redundant work was removable without platform binaries or numeric changes. Burst (a compiler the
  suite already has through Orbiters Toolkit, not a binary) compiles the registration solve's inner loops
  (`ReFitRegistrationKernels`: the matrix product and the conjugate gradients' updates over fixed ranges of nodes),
  called directly from the worker; in double precision, strict float mode and a fixed order, they give the same bits
  compiled or not.
- Filter BVH queries with structs over cached face normals (`FacingFilter`, `MeshSnapshot.FaceNormals`): no delegate,
  closure or cross product per triangle tested. Build hierarchies with a binned surface area heuristic (16 bins, the
  median below 40 levels or where no bin boundary separates the triangles), triangles stored in leaf order with their
  corners side by side, children's distances kept on the traversal stack, rays descending the nearer child first.
  Query a hierarchy of only
  the triangles that may be found when few are left (`SurfaceBvh.Build(snapshot, include)`), not the whole surface with
  a filter rejecting the rest.
- Skip work whose result cannot change: the coverage regularization re-tests a limit only when one of its groups moved
  since it was last met (same order, same arithmetic, identical output).
- Record where the time goes inside the slow phases (`registration-timing`, `deformation-timing`, the fit's set-up
  and rounds, the coverage's build, passes and regularization) and measure before optimizing.
- Judge a step by its processor time too, not only by the clock. A parallel loop over a few microseconds of work wakes every core
  for longer than the work takes (the registration's solver shares its ranges out over four threads), and one that allocates
  makes the threads wait for each other at the editor's collector (a point's bones and weights lie in place, `WeightTransfer`).
- Distance ties (a point equally close to two triangles, a ray through a shared edge) break by the lower triangle index,
  and bounds are widened by a rounding slack so no node holding a possible answer is pruned: a query's answer depends
  on the triangles only, never on how the hierarchy was built, refitted, traversed or seeded (`SurfaceBvh`'s remarks).
  Until revision 17 they broke by the layout, and each new layout moved metrics signed by the nearest face by a few
  samples. Summation orders are fixed too: neighbour lists are sorted by index, the registration's solver sums over at
  most 64 ranges whatever the core count, and the cloth fit's motion samples keep the heaviest, equal weights by index.

## Verification and Limits

The deterministic runner combines synthetic cases, both authored FBXs and optional licensed local regressions.
Missing prerequisites are skips, not passes. The v2 inserted-joint result is compared vertex-by-vertex and
shape-by-shape with v1 within 1 mm. Comparison to the separately authored result uses forward/reverse surface
statistics and triangle-quality bounds. Neither test implies universal submillimeter authored accuracy.

Inspect full debug hierarchies, target versus extra provenance, parent distances, leaf directions and per-bone
influence totals/counts/bounds. Offscreen previews are necessary additional evidence, not replacements for
measurements. Private mesh/photo artifacts stay under `Temp`.

The default suite excludes the selection-changing VRCFury build and active-scene Hoodie checks; both have
explicit separate entry points. Main-source standalone compilation excludes Orbiters/project references;
fresh-project UPM resolution remains a separate packaging check. See the README for commands.
