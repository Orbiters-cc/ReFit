# Validation Records

## 0.9.0: Bent Joints, Size, Tightness and Speed (revision 26)

**The suite.** Final state (3a22492, `r12`) against 0.8.4 and `r8` (the elastic fit before its weights and bent joints), 38 garments. The
suits of all three with the avatar where they are worn. `fbx` is a model with a 5 m tube and a horn, no clothing, and rules the sums of
skin; so they stand with and without it.

| | 0.8.4 | r8 | now | without `fbx`: 0.8.4 | r8 | now |
|---|---|---|---|---|---|---|
| skin just under or through the fabric, cm2 (seenPoke) | 4781 | 8190 | 3467 | 2083 | 1862 | 1681 |
| bare skin at any depth, cm2 (seenThrough) | 3564 | 2472 | 1797 | 3024 | 1407 | 1422 |
| creases, cm (seenCrease) | 10207 | 1500 | 1761 | 9768 | 1500 | 1739 |
| stretched fabric, cm2 (seenStretch) | 58127 | 23083 | 31050 | 56826 | 23083 | 24120 |
| bare skin (seenBare) | 16824 | 5284 | 5526 | 16824 | 5284 | 5526 |
| flaws with the shapes on (seenShape) | 10531 | 4182 | 4173 | 10531 | 4182 | 4173 |
| restSpikes | 7979 | 2651 | 2633 | 7834 | 2591 | 2538 |
| restReversed | 6129 | 695 | 737 | 6129 | 695 | 737 |
| restStretched | 25460 | 3549 | 3833 | 25450 | 3549 | 3814 |
| rest3mm | 10083 | 13713 | 13851 | 10056 | 13649 | 13808 |
| crouch3mm | 25068 | 27894 | 18864 | 25041 | 27830 | 18821 |
| spread3mm | 14834 | 20959 | 13749 | 14807 | 20895 | 13706 |
| shape3mm | 8733 | 11261 | 11202 | 8733 | 11261 | 11202 |
| motionAdded | 87259 | 96365 | 49842 | 87259 | 96365 | 49842 |
| weightTears | 877 | 836 | 2452 | 749 | 708 | 2452 |

Without the five suits as well, seenPoke is 2083, 1855 and 1677, seenThrough 3024, 1406 and 1419, crouch3mm 23742, 27397 and 17423.

- Worse than 0.8.4: rest3mm and shape3mm (clothing that hung off the body lies on it now, see revision 25 below), weightTears (weights of
  the skin change where the skin's do), and by garment `suit-pants` crouch3mm 251 to 774 and spread3mm 100 to 146, `suit-vest`
  seenStretch 125 to 198.
- `latex-catsuit` 116 to 148 cm2 and `latex-legs` 51 to 84 cm2 seenThrough against the commit before the last changes (0.8.4: 140 and
  126): ankle feathers that lie over the hem. At one ankle of `latex-catsuit` the hem is pushed out over them, and about 1 cm of its
  inner side shows. Left as it is.
- Damaged models and mirrored avatars (`ReFitDamagedInputTests`) came after the suite, in 346e407 and 1ec854d. Nine garments run again with
  them (`onesie`, `hoodie`, `suit-pants`, `latex-catsuit`, `comfy-sweater`, `rex-jacket`, `fishing-ultirex-shirt`, `fashion-ultipaw-jacket`,
  `lamiho-ultipaw-pants`) gave the same bits in every vertex and the same metrics, with shapes and poses.
- An avatar mirrored by a negative scale, in clothing that is not, had 254 of 3888 points inside the leg (none in 0.8.5): 0 now, with
  the bits of the plain one. Up to 1 km from the origin a fit differs by .04 mm at most, at 10 km by .4 mm (0.8.5: .06 and .9).

**Skin that a pose bares.** Skin covered at rest and bare in the pose, cm2 on a body of 1.8 m, all garments, with the clothing as the engine
poses it. `r10` is the state before the clothing under the avatar and the leant back (below); part of the hoodie's 3230 in its
squat was the harness placing bones wrongly.

| | 0.8.4 | r8 | r10 | now |
|---|---|---|---|---|
| crouch | 9356 | 10118 | 1409 | 1056 |
| squat (back leant) | 13156 | 13987 | 5263 | 1760 |
| legs spread | 1779 | 2930 | 984 | 915 |
| knees and hips bent | 7873 | 8662 | 1085 | 785 |
| `onesie`: crouch, squat | 5058, 4678 | 6036, 5374 | 8, 85 | 8, 85 |
| `hoodie`: crouch, squat | 321, 3119 | 261, 3404 | 124, 3230 | 124, 254 |
| `suit-pants`: crouch, squat | 463, 524 | 472, 537 | 446, 505 | 118, 129 |

Up against 0.8.4 by more than 5 cm2: `suit-jacket` crouch 35 to 65 and bent 12 to 38, `fishing-ultirex-jacket` squat 41 to 75, `rex-jacket` squat
31 to 46, `fishing-ultirex-shirt` crouch 9 to 24, `latex-sleevetop`, `comfy-sweater`, `comfy-tanktop`, `rex-jacket` bent by 5 to 9. Skin seen only through the inner
side of fabric, summed over the garments: rest 19 cm2 in 0.8.4, 18 now (28 as made); crouch 48 and 29, squat 43 and 35, spread 48 and 24,
bent 13 and 29.
**Skin at bent joints.** The bands of bare skin under the onesie's knees did not come from its weights: with the skin's weights straight
under each point, not evened out at all, 305 of 436 cm2 stayed bare. The leg is digitigrade: behind the knee the onesie spans a deep
crease with 3 cm of air, and in the crouch the skin deep in it gets ahead of the fabric. The ovals on the Ultinova's inner thighs are
fabric at the middle of two thighs that pass into each other by 2 cm. `BendingCover` (DESIGN.md) moves both at rest.

- The ovals needed the ties between the two trouser legs dropped where the legs part in a pose: tied, each leg held the other's fabric
  in its own skin.
- The bent wearer's shins go under it, as in the suite's crouch. Splayed with the thighs, the pose missed the last patch at the knee.
- Tried and dropped: weights corrected in the bent poses (tore the crotch and the crease); weights from the skin straight under each
  point; less evening out; drawing the fabric in at the groin (pulled the front of the crotch 97 mm); spreading the moves by
  averaging over neighbours instead of the elastic solve (ragged hems); a fourth round; new weights for raised fabric (it took the
  other leg's); the suite's squat as one more pose; raising fabric near its ends where it may not be drawn in (nothing gained).
- **The onesie's knees** still showed 53 cm2 in the crouch after two rounds, for three reasons: the pass looked with weights the
  garment did not get in the end, fabric drawn into the hollow could not be let out again, and the way out at rest is not the way out
  of a far bent knee. Now 8 cm2 (0.8.4: 5058). The groin keeps a crease of about 19 cm2 that is not seen from outside.
- **Hems** modelled as a fold had no open edge and were drawn in with the hollow, up to 9.6 mm; a fold counts as an end now.
- **The back leans** 20 degrees in the deep pose. No garment changes for the worse beyond 5 cm2 in any pose;
  `fashion-ultipaw-vest` 38 to 18 cm2 in the squat. The squat's spots on `fishing-ultinova-shorts` (inner thighs) and
  `lamiho-ultipaw-pants` (crotch) stay.
- The pass's shins stay under the thighs, the suite's crouch splays them: a slit of 4 cm2 at the inner knee of `suit-pants` shows in
  the suite only, and is left.

**Clothing beside its body.** The five `suit-*` cases measured clothing a metre beside its avatar (the prefab's root stands at x = -1),
and so read as perfect in every table below. They are placed where they are worn, and a case with less than half of the clothing near
its body now ends the replay with an error (`RequireWorn`). All figures of the suits before this section are void.

**Clothing under the avatar.** Two faults the corrected cases showed. Clothing refitted onto the avatar it is worn on was staged as part
of the source: no new weights, and no look at bent joints, without a word (`suit-*`). With a rebuilt armature, bones were matched to
the clothing's own copy under the avatar: 72 % of the weight of `hoodie` (arms, elbows, shoulders, hood) followed bones nothing moves.
The harness also put bones only the clothing has where the clothing had them, not where ReFit places them.

**Chest fur.** `fishing-ultinova-jacket`: tips of the chest fur, one part that lies over the jacket at the neckline, came 3 to
16 mm through its chest and straps. They are covered now. Lowering the islands of the body itself as
well opened `fishing-ultipaw-shorts` and `fishing-ultinova-shorts` at the back pocket: not done.

**A lining over the outer side.** Behind the zip pull of the same jacket the lining lies 2 to 5 mm over the outer side, about 3 cm wide. It is
made so: on the original avatar chest fur covers the place. Tried and dropped: holding the outer side over the lining in the solve (it
closed the place, but bent the waistband of `fishing-ultipaw-shorts` and sank zip pulls and buckles), and moving it out after the fit
only where a lining made behind it lies open (true to the original, so it leaves this place, and what it moved elsewhere was no lining
anyone saw).

**Size.** Every body is fitted at the size of a person. A sleeve and its body scaled by .4, 1 and 3 give the same fit up to the scale
within .2 mm at a person's size (`ReFitSizeTests`).

**The horn of `fbx`** is a part the source lacks, and stands far out of the tube. seenPoke counts skin within 12 mm of the fabric only, so
it read 0 there while most of the horn was bare; `seenThrough` counts bare skin at any depth, at a person's size. Fabric now moves out
of such a part from up to 40 cm, turned up to 60 degrees, and slides by .7 of the way:

| | bare skin, cm2 | rim pulled down, mm | mean error of the test |
|---|---|---|---|
| suite case, `r8` | 926 | 18 | .0116 |
| suite case, now | 353 | 19 | .0105 |
| FBX test (v1, v2), tube untouched | | | .0150 |
| FBX test, `r8` | 411 | 5 | .0133 |
| FBX test, now | 314 | 8 | .0256 |

The tests stay red (limit .01): the mean compares every vertex with one hand-made answer, and moving more of the tube to cover the horn
takes it farther from that. Turned up to 73 degrees it covered more (315 and 97 cm2) but left a notch
at the seat of `onesie`. The tip of the horn is a known limit; read seenPoke with and without `fbx`.

**Tightness.** Median room between the clothing and the skin, mm:

| garment | 0 | .5 (as made) | .9 |
|---|---|---|---|
| comfy-sweater | 15.5 | 11.4 | 9.9 |
| fashion-ultipaw-jacket over its vest | 35.7 | 30.0 | 23.7 |
| fishing-ultipaw-shorts | 18.1 | 14.0 | 12.4 |
| latex-catsuit | 7.1 | 4.6 | 3.3 |
| onesie | 11.6 | 10.1 | 8.4 |

**One bad shape.** 0.8.5 refused whole fits (`tube-geometry-invalid`) when a followed shape ruined closed tubes or loose parts. Fitted with
every shape of the body asked for, in both modes: `classy-chain` (156 shapes), `latex-collar` (195), `latex-corset` (195), `rex-jacket`
(488) and `fashion-ultipaw-vest` (497). All were fitted, no shape was thrown off, the only warning of the fit was `cloth-fit-limited`.

**Speed.** 0.8.4 and now, interleaved, registrations forgotten before each run. Of eleven runs each only those count in which other programs
left the processor alone (under 20 % of it): two of 0.8.4, four of now; the lowest of them, in seconds.

| garment | processor: 0.8.4 | now | share | clock: 0.8.4 | now | of it bending |
|---|---|---|---|---|---|---|
| comfy-sweater | 4.5 | 2.7 | 58 % | 3.0 | 2.4 | 7 % |
| hoodie | 7.1 | 3.4 | 48 % | 2.5 | 1.8 | 8 % |
| suit-pants | 2.3 | 1.2 | 52 % | 3.9 | 1.8 | 5 % |
| suit-vest | 5.9 | 2.8 | 48 % | 14.4 | 4.3 | 11 % |
| onesie | 13.2 | 6.2 | 47 % | 14.9 | 3.9 | 12 % |
| fishing-ultinova-jacket | 6.4 | 2.1 | 33 % | 8.6 | 3.4 | 5 % |
| fishing-ultirex-shorts | 13.9 | 7.8 | 56 % | 7.5 | 4.4 | 7 % |
| fashion-ultipaw-vest | 20.4 | 7.8 | 38 % | 14.7 | 6.0 | 12 % |
| lamiho-ultipaw-pants | 6.8 | 3.0 | 45 % | 4.6 | 2.5 | 6 % |
| **together** | 80.6 | 37.0 | 46 % | 74.2 | 30.5 | 9 % |

Any two of the four runs give 38.2 to 39.1 s together, 47 to 49 % of 0.8.4: under half as a whole, not for each garment.

Ten rounds of the drape in place of fourteen saved 5 % and gave some garments more creases: not taken. Not all of what the solver does
is stable on `latex-catsuit` and `fishing-ultirex-shorts`: rounding alone moves some points by millimetres there (the same input still
gives the same bits), so compare sums of metrics, not vertices.

## 0.9.0: Skin Weights Are Those of the Skin Under the Clothing (revision 26)

38 regression cases, before → after. Crouch and spread: clothing points over 3 mm in the body. motionAdded: covered skin
vertices that come through in the motion check and do not at rest.

| garment | crouch3mm | crouchWorstMm | spread3mm | motionAdded | weightTears |
|---|---|---|---|---|---|
| fashion-ultipaw-pants | 1180 → 1068 | 70.2 → 26.6 | 0 → 0 | 3181 → 1374 | 170 → 27 |
| lamiho-ultipaw-pants | 354 → 173 | 51.4 → 29.4 | 2 → 2 | 4073 → 1313 | 0 → 21 |
| lamiho-ultipaw-thighhighs | 140 → 83 | 35.9 → 30.7 | 0 → 0 | 1321 → 953 | 0 → 20 |
| fishing-ultipaw-shorts | 1525 → 328 | 81.8 → 47.2 | 175 → 10 | 3932 → 993 | 6 → 5 |
| fashion-ultipaw-jacket | 453 → 333 | 81.0 → 48.3 | 1 → 1 | 4479 → 3772 | 253 → 76 |
| fashion-ultipaw-vest | 242 → 172 | 71.2 → 12.3 | 0 → 0 | 4250 → 3320 | 279 → 117 |
| onesie | 3287 → 2147 | 99.5 → 41.4 | 1617 → 1474 | 4184 → 2131 | 124 → 336 |
| fishing-ultinova-shorts | 785 → 447 | 38.0 → 49.9 | 95 → 262 | 4124 → 2403 | 6 → 11 |
| lamiho-ultinova-pants | 154 → 131 | 45.3 → 23.7 | 86 → 69 | 3054 → 2127 | 0 → 4 |

All cases but the suits: crouch 21331 → 17010 (in the skin the fabric lies on: 10309 → 5513), spread 12848 → 12846 (1739 →
1308), motionAdded 95144 → 77803, weightTears 2571 → 2244.

- The clothing as fitted at rest is the same to .01 mm, except the four jackets fitted over another garment (mean .01 to .09
  mm, 9.5 mm at most): the garment under them bends otherwise in the pose they are fitted in.
- Up: fishing-ultinova-shorts, classy-pants and comfy-sweats when spread or crouched, against the other thigh or the calf (in
  their own skin they go down), and the tears of the onesie, the catsuit, the sleeve top and the Ultinova shirt, where
  triangles of 2 to 4 cm span the skin's own changes. rex-jacket's motionAdded: 7359 → 8157.
- The poses turn legs only: for sleeves there is the motion check, no picture.
- The poses now move clothing My Avatar put on by the outfit's links. Turned about its own joints, 8 cm from the avatar's,
  fashion-ultipaw-pants read 5340 points in crouch where 1180 are: older crouch and spread numbers of such cases do not compare.
- The weight step, two runs each, before → after: classy-chain 196-231 → 217-230 ms, classy-pants 67-130 → 92-146, comfy-sweater
  58-61 → 66-76, hoodie 20-33 → 33-38, onesie 326-952 → 280-299, rex-jacket (18305 vertices) 320-397 → 390-501. Clothing that
  keeps its armature did without this step and now takes .01 to .6 s for it.
- What was left, fabric that rests inside the body between the Ultinova's thighs and the onesie's band over the knees, is covered
  by the section above.

## 0.9.0: The Cloth Fit Is One Elastic Solve (revision 25)

One constrained elastic solve (DESIGN.md) fits the clothing, its layers and every shape. The push and smooth passes, the cover over a
larger body, Fix clipping and their settings are deleted. Regression suite, 38 cases, 0.8.4 (`base3`) against `r8` (3d033a2):

| over the 38 cases | 0.8.4 | elastic |
|---|---|---|
| skin through the fabric, cm2 (seenPoke) | 4781 | 8183 |
| creases, cm (seenCrease) | 10036 | 1424 |
| stretched fabric, cm2 (seenStretch) | 57948 | 22760 |
| bare skin (seenBare) | 16824 | 5284 |
| flaws with the shapes on (seenShape) | 7336 | 3662 |
| restSpikes | 7925 | 2496 |
| restReversed | 6039 | 670 |
| restStretched | 24867 | 3266 |
| rest3mm | 9039 | 13461 |
| restUnder3mm | 8813 | 9605 |
| crouch3mm | 23793 | 27461 |
| shape3mm | 8039 | 10883 |
| motionAdded | 86260 | 95029 |
| weightTears | 904 | 863 |

Skin through the fabric without the `fbx` test model goes from 2083 to 1855 cm2. `fbx` itself goes from 2698 to 6328: its tube no longer
lies in torn strips across the horn, and does not go round it either; the model is 5.2 m tall and the solve's reaches are those of a
person.

More fabric points count as inside the skin at rest and in a crouch, mostly because clothing that hung beside the body or was torn
now lies on it. Per garment:

- `classy-chain` crouch3mm 4279 to 7547: the chain was half sunk in the neck, now it lies whole on the skin, in the neck fluff.
- `fishing-ultinova-jacket` rest3mm 665 to 1303, seenPoke 28 to 120: the panels flared off the body like wings, now they lie on it under the
  big feathers. One feather tip still comes through each chest panel.
- `latex-catsuit` and `latex-legs` seenPoke 272 to 546 and 248 to 456: the ankle feathers lie wholly over the legs, not cut in half.
- `onesie` rest3mm 854 to 1522: fabric under the mane and tufts, which now lie wholly over it.

Skin coming through in the crouch comes from the skin weights, not from the fit.

**Normals.** Clothing whose bones are brought to another body's joints is lit as its surface lies; skinned normals drew dark holes on the
shoulders of `hoodie` and `fashion-ultipaw-jacket`. The skin under each point is still found with the skinned normals: with the turned
ones a collar of `fishing-ultirex-jacket` took the neck for its skin and stood up against it.

**Checks.** Five cases run again gave the same metrics. Editor tests: 82 pass, 4 need Unity's own runner (log scope). Failing: the
coverage stance check, and with it the dense peaks check (0.8.4 fails it the same way; the peaks alone pass); the inserted joint (0.0011,
limit 0.001; before too); the window run (log scope); FBX v1 and v2 (mean 0.0135, limit 0.01; over it before too, by less).
Two checks have other limits: the jacket over a shirt keeps at least 1.5 mm (was 4; it gives way as cloth and keeps 2), and the onesie
may have 60 samples more than 3 mm inside the skin, of 31813 (47 measured, 50 in the garment as made).

Tried and dropped: a ray straight out where no skin faces the fabric; stopping once most contacts are met; room of 5 mm between layers
(more creases and stretch); covering short tips on resized clothing or on separate parts (worse `latex-catsuit` and
`fishing-ultirex-jacket`, the `fishing-ultinova-jacket` tips stayed).

## 2026-11-03: Fix Clipping Without Spikes (unreleased)

The 0.7.6 pass halved the clipping but added spikes (lone vertices of low-poly clothing sunk 10 to 16 mm, pushed out
alone), reversed triangles and clipping under the latex corset's shapes; 24 cells were worse beyond noise. Changed:
triangle centres count (a centre lacking room moves its corners); the field only around the fabric lacking room, in
clusters split to at most 2 million cells of 2.5 mm; its way out checked against the nearest skin, and pushes leaving a
point deeper by the nearest skin dropped; fabric moves only from half a millimetre short of its room; a quality guard
halving, then dropping, pushes that make a spike (4.5 mm unlike the neighbours), a turned-over triangle or an edge outside
half to twice its length that the fit did not have; the fixed deltas for the rest mesh only (shapes as without the fix).

Regression suite, 38 cases, `declip-off` (2026-11-02, rerun 2026-11-03 on 3 cases: identical) against `d4-on`:

| over the 38 cases | off | 0.7.6 on | now on |
|---|---|---|---|
| rest3mm | 8866 | 4695 | 4657 (-47 %) |
| restUnder3mm | 8713 | 4245 | 4349 (-50 %) |
| shape3mm / shapeUnder3mm | 7378 / 6685 | 4168 / 3269 | 3806 / 3099 |
| spread3mm / crouch3mm / crouchShape3mm | 13761 / 23641 / 9280 | 9714 / 19689 / 6092 | 9632 / 19593 / 5730 |
| bareUnder3mm | 9082 | 6195 | 8166 |
| restSpikes | 7964 | 8351 | 7994 |
| restReversed | 6013 | 6695 | 5961 |
| restStretched | 25029 | 24918 | 24966 |
| motionAdded / weightTears | 86746 / 877 | 87376 / 877 | 87166 / 877 |
| restWorstMm (sum) | 1026 | 1012 | 1008 |
| engine time | 537 s | 661 s | 715 s |
| cells worse beyond noise | | 24 | 2 |

Still worse beyond the suite's noise (a tenth and 2): `fashion-ultipaw-jacket` bareUnder3mm 63 → 76 (the jacket under the
Ultipaw without its muscles: the harness fits the vest under it with the fix too, and the jacket's cover over the fixed
vest moves 7477 of its 10398 vertices; a dry run of the pass, everything computed but nothing applied, gives the off
result exactly, and two runs on give the same result) and `latex-arms` motionAdded 27 → 33 (911 → 913 covered skin
vertices; arms down +3, elbows at the sides +2, elbows forward +1; worst unchanged at 4.8 mm). The motion check leaves out
skin already through the fabric at rest, so fixing rest clipping can only add to what it counts. By the rule (on only if no
case is worse), the default stays off.

Trials on the 13 worst cases first (labels in `Library/ReFitTests/regression/`): triangles, clusters and guard together
(`g-all`) brought spikes from 2567 (0.7.6) to 2307 (off 2298) but took 12 times the engine time (fields over all fabric
within 5 mm of the skin: 32 million cells on the catsuit); fields only around fabric lacking room (`g3`): 2.3 times;
clusters split to 300 000 cells (`d2-on`): the onesie 943 → 1613 at rest (small fields cut through the ThiccWiker read its
inside wrong; fixed by the nearest-skin check, kept at 2 million cells); only fabric inside the skin moving (`g6`): no
change. Tests: `ReFitDeclipTests` 7 (a lone vertex dented 13 mm into the body never moves more than the guard's 4.5 mm unlike
its neighbours), 7/7 offline under Mono and in the editor; `ReFitPushOutTests` 4/4 (the brush on the shared core);
deterministic suite 90 of 94 (the 2 known failures, the window run's log scope and the dense peaks' coverage stance; the 2
explicit VRCFury/scene checks skipped). The released code was checked against `d4-on` after the trial switches were removed:
the same rows on 3 cases (`final-check`). Cache revision 16.

## 2026-11-02: Fix Clipping Measured: Stays Off by Default

The regression suite on all 38 cases, `declip-off` (`declipAfterFit=false`) against `declip-on` (`=true`), at 0.7.5:

| over the 38 cases | off | on |
|---|---|---|
| rest3mm (clothing over 3 mm in the body at rest, authored clipping excepted) | 8866 | 4695 (-47 %) |
| restUnder3mm (however authored) | 8713 | 4245 (-51 %) |
| shape3mm / shapeUnder3mm | 7378 / 6685 | 4168 / 3269 |
| spread3mm / crouch3mm / crouchShape3mm | 13761 / 23641 / 9280 | 9714 / 19689 / 6092 |
| restStretched | 25029 | 24918 |
| restSpikes (a vertex moved 5 mm unlike its neighbours) | 7964 | 8351 (+4.9 %) |
| restReversed | 6013 | 6695 (+11 %) |
| weightTears / motionAdded | 877 / 86746 | 877 / 87376 |
| engine time | 537 s | 661 s (+3.3 s a case: the field) |

rest3mm is lower in 28 cases and equal in 9 (the suit's pieces, clothing that did not clip); restWorstMm is lower in 9,
higher in 5 by 0.1 to 0.7 mm. The chain gains most (4313 → 1241). Worse beyond the suite's noise (a tenth and 2):
restSpikes in latex-catsuit 45 → 65, latex-legs 0 → 19, latex-panties 0 → 5, latex-sleevetop 18 → 25, comfy-sweater
238 → 282, comfy-tanktop 139 → 158, fishing-ultinova-jacket 288 → 337; shape3mm in latex-corset 219 → 293 and jockstrap
25 → 33; restReversed in the onesie (1217 → 1746), the tank top, the panties and the turtleneck. The plan's rule (on when
rest3mm/restWorstMm improve without restStretched, restSpikes or shape3mm worse beyond noise) is not met: **the default
stays off** (`ReFitSettings.DefaultDeclipAfterFit`, Orbiters Toolkit's `RefitPreferences.DefaultFixClipping`).

Where the spikes come from (per-vertex outputs, `Library/ReFitTests/cases/*-vertices.csv`): the comfy sweater is 3596
vertices; 231 move, 55 by over 5 mm (up to 16.5 mm), lone vertices at the armpits and upper arms sunk 10 to 16 mm while
their neighbours, centimetres away, lie outside. Pushed out, each stands out of its neighbours by more than the 5 mm the
harness counts. Tried on the 13 cases concerned (labels `t-*` in `Library/ReFitTests/regression/`), none within noise on
spikes:
- the push shared with 3 or 6 rings of fabric around it (`t-r3p3`, `t-r6p6`): spikes 2567 → 2495 / 2501 (off 2298), a
  little less clipping; the tank top's stretched and reversed triangles worse;
- a cone (the push lifting the fabric around it 0.1 to 0.3 m less per metre, as the drape does: `t-c20`, `t-c30r3`):
  2531 to 2588;
- only pushes up to 6 or 4 mm, deeper points left as fitted (`t-d6r3`, `t-d4r3`): 2503 / 2517; latex-legs still 0 → 14;
- the nearest skin's exact distance within two field cells (`t-x`, `t-xr3`): the large garments' fields have 3.9 to
  4.4 mm cells (the 4 million cell cap), whose trilinear distances let latex legs needing at most 4 mm move up to 8.3 mm;
  measured exactly, the pass found deeper lone points and spikes rose (latex-catsuit 96, latex-legs 27).
The released pass is kept unchanged (the trials are not in it). A better push needs the fabric between vertices (the
harness samples triangle centres too) or a finer field over the clipping parts only; to be done with renders.

Tests in the editor (MCB Test, 2026-11-02): `ReFitDeclipTests` 6/6 (the cache identity included), `ReFitPushOutTests`
4/4 (the brush on the shared core). Deterministic suite: 90 of 94, the 2 known failures (the window run's log scope,
the dense peaks' coverage stance) and the 2 explicit VRCFury/scene checks skipped.

## 2026-11-02: Fix Clipping After the Fit (0.7.5, revision 15)

`ReFitDeclip` after both fits (`declipAfterFit`, room `declipRoomMm` = 1 mm), and the push-out brush on its core.

- `ReFitDeclipTests` (6, new), on a UV sphere body of 10 cm (48 × 96) under 2.5 mm field cells: a whole shell sunk 3 mm
  comes out with every point at least 0.7 mm out (room 1 mm less the field's 0.3 mm interpolation slack), within 0.5 mm
  of one radius, no edge past 2× its length, nothing held by the seam guard; a shell sunk on one side only moves that
  side (fabric with its room stays exactly where it was); fabric made 4 mm under its body keeps it 3 mm under this one
  (clothing made for another body gets the full room instead); a 1 cm bead 3 mm under the skin on a garment standing
  2 cm off moves out as one piece and the garment does not move; fabric 2 cm off builds no field; the two settings change
  the cache identity and parse as harness overrides. The five geometry fixtures passed outside Unity (Unity's Mono on the
  type-checked assemblies, with the one native call on the path, `Bounds.Contains`, replaced in a scratch copy): 1.2 s,
  0.6 s, 0.8 s, 64 ms, 28 ms. Not yet run in the editor (no MCB Test editor or MCP bridge was available): those six and
  the existing `ReFitPushOutTests` (the brush on the shared core); since run, see above.
- **Default: off until measured.** The regression suite on every case with it off and on decides it:
  `ReFitRegressionSuite.Start("declip-off", null, "declipAfterFit=false")`, then
  `ReFitRegressionSuite.Start("declip-on", null, "declipAfterFit=true")`, then `Compare("declip-off", "declip-on")`.
  On by default when `rest3mm`/`restWorstMm` improve and `restStretched`, `restSpikes` and `shape3mm` do not get worse
  beyond the suite's noise (a tenth and 2). Run since: it stays off (above); with it off the fit is as before (the pass is
  skipped whole).
- Shape frames are not fixed again (rest only): each frame would need its own field over the shaped body (about 1 to 3 s
  each on a garment, several shapes per refit). The shapes drape from the fixed fit.
- Revision 15 (was 14); the settings' JSON is in the transfer identity, so `declipAfterFit`/`declipRoomMm` key cached
  transfers, and Orbiters Toolkit's refit cache keys `RefitJob.FixClipping`.

## 2026-10-22: Shapes Made With What the Body Shows, Authored Normals (0.7.3)

Taken from Haï's Starmesh Transfer Blendshape (MCB Test's `reports/ReFit and Starmesh Transfer Blendshape.md`): its
Inverse for shapes given to clothing alone, and normals that keep the authored ones.

- `ReFitShapeSurfaceTests` (5, new): clothing made over a shown bump is as authored at the body's weight (positions
  within 0.01 mm, normals and tangents within 0.5°) and its rest lies 1 to 12 mm over the body without the bump (the
  top of the bump was 25 mm out); clothing made flat before the body was flexed follows from zero, its rest and normals
  untouched; a shape that dents the body is told apart both ways; `madeWithShapes` wins both ways; a flat-shaded tent a
  shape moves keeps each face's normal within 3° at full weight (the welded smooth normal at its ridge is 27° off both
  faces).
- The FishingOutfit shirt fitted onto the Ultipaw with its muscles (`fishing-ultipaw-shirt`), baked into a plain shirt
  made over them, then given `orbit muscles` alone: taken for made with them (its points 17 mm over the muscled body,
  37 mm over the body without them, neither in the body). At 100 it is the authored shirt (0.0 mm; fitted at zero as
  before: 22 mm off on average, 50.5 at most, the chest bulging out twice and the forearm through it at the hip, 78
  points under the body instead of 50); at 0 it is within 4.2 mm on average of the same fit made without the muscles
  (23 mm before) and 47 points under the body instead of 74. Baked without the muscles instead, it lies in the muscled
  body (1155 points) and is taken for made before them: it follows from zero exactly as before (36 points under the
  body at 100). Renders: `Library/ReFitTests/cases/srf-*.png`.
- A per-point vote against the gap the clothing keeps where the shape moves nothing took that shirt for made without the
  muscles: the shape moves nearly all of the skin under it, and the 41 points left (collar, hems) stood 35 mm off.
- Deterministic suite: 90 of 92, the same two failing at 0.7.2 (dense peaks' coverage stance, the window run's log
  scope). The NUnit fixtures: 29 of 29.
- Regression `r13` (0.7.2) → `srf1`, 14 cases: no case worse, engine time 291 → 292 s. Geometry is identical except the
  FashionSuit jacket fitted over the vest, which now wears its authored normals: 37 points under the bare body instead
  of 39, motion 3455 instead of 3463.

## 2026-10-19: The FashionSuit on the Ultipaw through My Avatar (0.7.0)

Reported (screenshot): the FashionSuit made for the Vulper, put on the Ultipaw by My Avatar ("made for another body:
shrunk to 91 %") and refitted, still showed the fur under the arms through the jacket and the shins through the
trousers. Two new cases replay it (`fashion-ultipaw-jacket`, over the vest, and `fashion-ultipaw-pants`, placed like the
FishingOutfit ones, following the shapes My Avatar's refit followed); the 34 cases measured with the code committed
before (`exit2all.tsv`, `fashion0.tsv` for the new ones) and now (`made2.tsv`).

What kept the clipping:
- My Avatar never asked for the coverage: Orbiters Toolkit's `ClothingCoverage` knew garments by whole words (`jacket`,
  `pants`), and the suit's pieces are named `FashionSuitJacket`, `FashionSuitPants`, `FashionSuitVest`. A joined name is
  now the thing its last word names (`ShirtButton` stays a button), and vests count, fitted between shirt and jacket.
- Covered, the trousers were still taken for clothing made for the Masculine Canine: 4 % of them lay more than 5 mm in
  it (the calves), under the 10 % that tells clothing made for another body, and as little as the FishingOutfit on the
  Ultirex's original, made for it (4.4 %). My Avatar knows: clothing resized onto the avatar and not made for its
  original base is made for another body (`ClothingCoverage.Resized`, `RefitJob.MadeForAnotherBody`,
  `ReFitSettings.madeForAnotherBody`), and the share is no longer asked then.
- The coverage then pushed the waistband out over the Ultipaw's hips and the belt, its loops and buckle (separate
  pieces, 100 to 340 vertices each) stayed under it: the coverage repair carried pieces only for clothing placed on its
  own target with the layer order kept, and the drape not at all; its untangling relaxed the waistband out past them (4
  to 11 mm). Pieces of clothing made for another body now follow the fabric under each part of them in both, and the
  repair's closed rings part by part (carried whole by the largest correction, a belt slid forward and sank at the
  back).

| Case | Under the body, default | In the body at rest (3 mm) | Spikes | Crouch (3 mm) | Without the shapes | Motion added |
|---|---|---|---|---|---|---|
| FashionSuit jacket | 431 → 33 | 48 → 5 | 468 → 238 | 569 → 520 | 83 → 27 | 4353 → 5018 |
| FashionSuit trousers | 136 → 22 | 114 → 65 | 236 → 105 | 5014 → 3683 | 67 → 12 | 3218 → 2823 |

In pictures the arms and the chest under them no longer come through the jacket, nor the calves and the backs of the
knees through the trousers; the belt, its loops and buckle sit on the waistband. The jacket's motion count rose with the
skin it now covers at rest (it lay under the sleeves before). The engine takes longer on these (the coverage passes and
the vest under the jacket covered too: 17 s to 28 s for the jacket).

The other cases: clothing not made for another body is unchanged (identical measures). Of the FishingOutfit, whose
pieces now follow the fabric: the vest's strap, buckle and D-rings and the shorts' pocket flaps and buttons show over
the fabric again, which the measures count as the vest's crouch 864 → 702, its motion 456 → 568, the Ultipaw shorts'
crouch 2759 → 2514, the Ultirex shorts' crouch 1023 → 1312, the Ultinova shorts 340 → 363 vertices under the body
(renders alike but for the pieces on top).

Tried and rejected: details (buttons, rings) following all the drape does to the fabric, not only its push (the Ultipaw
shorts 32 → 48 under the body); pieces of every clothing following it (the onesie's zipper carried up to 45 mm by the
collar beside it, 946 → 1070 samples in the body); only pieces lying on fabric along their normal (worse on both, 1300).

Asked as well, still open: the FishingOutfit shorts' hems on the muscled Ultinova sit up to 1 cm into the front of the
knees over their last 2 cm (see the motion checks below). Placed on the Novabeast, the hems lie 15 to 20 mm inside its
knees, turned some 70 degrees off the skin; the cloth fit finds no fabric over the knees' counterparts, and the coverage
of sleeves and legs leaves a hem's last 3 cm as made (a cuff pressing in). Counting hem fabric buried deeper than a cuff
presses (8 mm) as the leg's covered nothing more: the fabric is turned too far from the skin for the leg's rule to see
it. Not kept.

Tests: `ClothingCoverageTests` (joined names, vests, layer order, `Resized`), `RefitRecordsTests` (the cache key and the
runner pass `MadeForAnotherBody`), through reflection.

## 2026-10-19: Motion Checks over the Shown Muscles (0.7.0)

Asked: with the followed shapes fitted as shown (below), four motion checks rose: the Ultinova vest 151 to 551 skin
points coming through in motion, the Ultirex vest 430 to 587, the Comfy sweats 125 to 245, the Ultinova shorts 4372 to
4953. Measured with `ReFitRegressionSuite` on all 32 cases (`exit2all.tsv`) against the fit committed before
(`final3.tsv`) and the code before the shown fit (`head.tsv`).

The Ultinova vest's was real. The straps, sunk into the muscled shoulders as the vest was placed, were pushed down over
the upper arms by the coverage drape and stretched across them when the arms rose: they moved 116 mm on average from
where they were put (73 before the shown fit, 14 by the cloth fit alone). Two things pushed them:
- The rule keeping one limb's fabric off the other limb (clothing made for another body) counted the shoulders as arms:
  skin of the arm pushed the strap as its own sleeve. The limbs are now the source's from the upper arms down
  (`HumanoidBoneMapper.ClassifyBones(..., shouldersInTorso: true)`): motion 551 to 320.
- The armpit's skin, its way into the body reaching the strap past the middle of the shoulder, pushed it out its own
  way. The check that the way does not leave the body first now also sees the skin hidden as enclosed (under the mane
  and the muscles), and goes on twice as far as the fabric lies: past the middle of a part, the skin across takes the
  fabric out, the short way. Straps move 60 mm, motion 156.

| Case | Motion added | Under the body, default | In the body at rest (3 mm) | Without the shapes |
|---|---|---|---|---|
| FishingOutfit Ultinova vest | 151 / 551 / 156 | 677 / 502 / 547 | 986 / 734 / 767 | 395 / 377 / 416 |
| Onesie (ThiccWiker) | 3241 / 3241 / 3186 | 617 / 617 / 473 | 1261 / 1261 / 946 | 755 / 755 / 627 |
| FishingOutfit Ultinova shirt | 1930 / 1938 / 1949 | 153 / 154 / 147 | 238 / 235 / 261 | 147 / 107 / 132 |
| FishingOutfit Ultipaw shirt | 4131 / 4475 / 4221 | 30 / 21 / 30 | 10 / 11 / 11 | 40 / 18 / 16 |
| FishingOutfit Ultipaw vest | 736 / 424 / 456 | 14 / 3 / 4 | 0 / 0 / 0 | 19 / 0 / 1 |
| FishingOutfit Ultirex shorts | 5768 / 4581 / 4734 | 177 / 181 / 183 | 261 / 1 / 1 | 207 / 146 / 148 |

(before the shown fit / committed shown fit / now; the other 26 cases are unchanged.) The onesie's deterministic case
passes again (946 samples, 1250 allowed). In pictures the Ultinova vest's armholes are clean, without the torn flaps
hanging over both upper arms.

The other three rose mostly through the motion check's way of counting. It follows only skin under the fabric at rest,
each point against the fabric nearest it then, turned either way, within 5 cm. Where the muscled Ultinova's thighs meet,
it matches the inner thighs at the crotch of the sweats with fabric 2.5 to 4.5 cm away that faces them; a step takes the
thigh 10 cm forward of it, counted 75 mm through (before the shown fit the same skin lay 2 cm under its fabric and went
deeper under it in a step). Counted instead along a ray straight out of each skin point (the first fabric met turned
away from the skin covers it), the skin covered at rest that shows in a pose, before the shown fit / now:

| Case | At rest, outside a fabric | Steps (left, right) | Crouch | Arms (up, forward, down) | Twists |
|---|---|---|---|---|---|
| Comfy sweats | 193 / 1 | 985, 930 / 933, 976 | 1593 / 1679 | 0 / 0 | 0, 0 / 0, 1 |
| FishingOutfit Ultirex vest | 13055 / 14917 | 0 / 0 | 488 / 70 | 407, 267, 340 / 110, 42, 64 | 3146, 3130 / 639, 637 |
| FishingOutfit Ultinova vest | 1067 / 1270 | 0, 1 / 3, 0 | 10 / 30 | 52, 47, 76 / 29, 52, 67 | 66, 58 / 43, 39 |
| FishingOutfit Ultinova shorts | 1014 / 1996 | 1215, 1191 / 1342, 1280 | 2249 / 2211 | 0 / 0 | 5, 4 / 9, 4 |

The sweats move about as before (the crouch 5 % more); the Ultirex vest comes off the body far less in motion (at rest
more skin lies outside it, as under the body: below). The Ultinova shorts are worse at rest: over their last 2 cm their
hems sit up to 1 cm into the front of the muscled knees, as tight cuffs (half of the skin through the shorts at rest;
the coverage leaves a hem's last 3 cm as made: pushed out, it flares); in steps 7 to 10 % more shows. Renders of the
shorts are alike.

Tests: the deterministic suite through the stepped runner, 86 passed, 2 skipped, 2 failing on the code before the shown
fit as well (the dense-peaks coverage stance; the window run, which passes in its own log scope). The 32 cases take 4 %
longer (326 s to 340 s: one more surface index per drape where skin is enclosed). `ReFitCacheIdentity.Revision` 9.

Still open: the Ultinova shorts' hems over the muscled knees; the Ultinova vest has 45 more vertices under the body than
the committed shown fit (547; 677 before it).

## 2026-10-19: Followed Shapes Fitted as the Target Shows Them (0.7.0)

Asked: an MCB custom base shows its muscle shapes at 100 by default, and ReFit fitted the clothing with them at zero, then
added them by a clothing shape draped from that fit (one drape of 48 passes, stopped with 50 to 300 fabric points still
pushed): what showed by default was the least accurate result. The clothing is now fitted with the followed shapes the
target shows, and each of those shapes is the drape taking it away; the refit gives back what it shows (DESIGN.md,
"Shapes the target shows").

Measured with `ReFitRegressionSuite` on the 16 replayed cases that follow a shape the target shows (the Ultinova outfits
with "orbit muscles 9", the FishingOutfit on the three custom bases, the onesie), against the committed 0.7.0 code run
again on them (`head.tsv`: `fix2.tsv` predates the star-pose gate for the Ultipaw cases); final run `final3.tsv`. The 16
other cases are identical.

| Case | Under the body, default | Without the shapes | In the body at rest (3 mm) | Motion added |
|---|---|---|---|---|
| Classy turtleneck | 217 → 213 | 186 → 169 | 183 → 152 | 591 → 481 |
| Classy pants | 144 → 127 | 142 → 114 | 137 → 32 | 708 → 415 |
| Classy chain | 4517 → 4292 | 4334 → 5898 | 4642 → 4313 | 0 → 0 |
| Comfy sweater | 142 → 150 | 184 → 113 | 109 → 110 | 724 → 808 |
| Comfy sweats | 56 → 53 | 53 → 56 | 29 → 34 | 125 → 245 |
| Comfy tank top | 48 → 49 | 38 → 57 | 74 → 70 | 69 → 58 |
| Onesie (ThiccWiker) | 617 → 617 | 755 → 755 | 1261 → 1261 | 3241 → 3241 |
| FishingOutfit Ultipaw shirt | 30 → 21 | 40 → 18 | 10 → 11 | 4131 → 4475 |
| FishingOutfit Ultipaw shorts | 22 → 32 | 0 → 21 | 42 → 67 | 4818 → 3712 |
| FishingOutfit Ultipaw vest | 14 → 3 | 19 → 0 | 0 → 0 | 736 → 424 |
| FishingOutfit Ultinova shirt | 153 → 154 | 147 → 107 | 238 → 235 | 1930 → 1938 |
| FishingOutfit Ultinova shorts | 337 → 340 | 272 → 139 | 282 → 457 | 4372 → 4953 |
| FishingOutfit Ultinova vest | 677 → 502 | 395 → 377 | 986 → 734 | 151 → 551 |
| FishingOutfit Ultirex shirt | 125 → 62 | 140 → 46 | 220 → 17 | 6857 → 6597 |
| FishingOutfit Ultirex shorts | 177 → 181 | 207 → 146 | 261 → 1 | 5768 → 4581 |
| FishingOutfit Ultirex vest | 82 → 257 | 76 → 302 | 624 → 473 | 430 → 587 |

In pictures: the Classy pants keep their waistband, fly and belt loops over the muscled thighs (they were dented and
torn); the Ultirex shirt sits at the neck with clean sleeves, the vest over it (3 vertices under the shirt instead of
327); the Ultinova vest drapes over the muscles, without the shirt's hole at the chest (the shirt frays under its
armholes); the Ultinova shorts keep two legs and their pockets. The engine takes the same time in
all (233 s for the 16 cases).

What did it, and what was tried:
- Fitting straight onto the muscles: the source laid onto them reached too little of the Ultinova (Classy pants: 8 % of
  the skin under them unreached, the cloth fit skipped, 44 s in the projection passes), and laid the Novabeast within
  6 mm (95 %) instead of 2.5. The source is laid onto the target without the shown shapes, then carried by them.
- Skin weights matched on the muscled body moved the tank top's hips onto the thighs in steps (motion 69 to 816); matched
  on the body without the shapes, they are the committed ones (58).
- The thighs spread for the coverage when the muscled thighs meet: the FishingOutfit shorts, skinned to the hips down the
  thighs, came back through (Ultipaw 22 to 197 under the body). Rejected: the gate looks at the body without the shapes.
- Where the muscled Ultinova's thighs meet, the coverage pushed the inner panel of one leg of the shorts out around the
  other thigh (draped up to 204 mm: the legs merged into a skirt). Fabric of one limb is no longer pushed out over the
  other's skin, for clothing made for another body (on all coverage it moved the onesie, 1261 to 1270). A broader guard,
  fabric made more than 10 cm from the skin's counterpart, hurt the Ultirex sleeves (118 to 159): rejected.
- The passes without the cloth fit took a shown shape away the same way, but their clearance and coverage only push
  out: the FBX fixture's base lay 28 mm from its authored result (10 allowed) and the onesie clipped more (1261 to 1607
  samples). They fit at zero again, from the target captured without the shapes (its own enclosed skin): identical to
  the committed results, FBX tests passing.
- Twice the fit's drape passes when shapes are shown: no gain, the Ultinova vest twice as slow. Rejected.
- Enzo saw the FishingOutfit sitting too high on the Ultirex. Its armature stood on the avatar's (and the Rexouium's)
  bones; the stage scaled the Rexouium by 0.965 to the Ultirex's bounds (ears and feathers at their weights), the shirt
  in the avatar's space was left 4 to 6 cm above it, and the fit carried that onto the target (shirt up 7 cm on average,
  its collar onto the muzzle, half of it bound to head skin; the coverage then tore the sleeves over the arms). Clothing
  lined up with the source as it stands now keeps the source unscaled: the shirt moves 4 mm on average.

Tests: the deterministic suite (90 cases through the stepped runner, the window run in its own log scope) passes but for
the cases failing on the committed code as well (the dense-peaks coverage stance, the onesie's 1261 samples over its
1250 limit). New: a followed shape the target shows is fitted with it (the cloth fit at 25 %, the projection passes at
100 % fitting at zero); the case "active non-target body blendshapes do not affect primary refit", stale since the
target is fitted as it shows, now checks that such a shape moves the refit with the body. `ReFitRegressionSuite`
resumes after a domain reload (another package compiling in the same editor dropped a run).

Still open (the motion checks: see the record above): the Ultirex vest's 257 vertices under the body (its dorsal spikes,
the avatar's own, through it; it rose over them before); the Ultipaw shorts' hems at the back of the knees, kept as
tight cuffs over the muscled calves (22 to 32); the Comfy sweater's shoulder blades, under the body as authored (142 to
150); the Ultipaw shirt's neckline 1 cm more open at the front. With the muscles off, clothing stands a little looser
than a fit made there. Shapes-only transfers still add followed shapes from zero (no refit shape to give them back).

## 2026-10-18: Clothing Made for Another Body on the Custom Bases (0.7.0)

Reported: the Rexouium FishingOutfit put on an Ultipaw by My Avatar (resized to 91 %) and refitted from the original base
with the muscles on came out half fitted, skin through the sleeves, the shorts and around the vest. Nine cases replay it
(`ReFitCaseValidation.CustomBaseCases`): its shirt, shorts and vest (over the shirt, fitted first) on the Ultipaw, the
Ultinova and the Ultirex, each with its custom base's default shapes (the muscles at 100) and following its muscle
shapes, placed as My Avatar places it (`AttachmentFit` onto the avatar, then the line-up with the original base) and
refitted as Orbiters Toolkit asks (armature kept, default tightness, coverage when `ClothingCoverage` asks for it). The
regression table gains the clothing vertices more than 3 mm under the body however they were authored (`restUnder3mm`,
`bareUnder3mm` without the followed shapes, `shapeUnder3mm`): the older count leaves out what already lay under the body
as made, which for clothing made for another body is the whole problem.

Vertices under the body with the default shapes on, 0.7.0 as first committed then now: Ultipaw shirt 760 to 30, shorts
1159 to 22, vest 1216 to 14 (59 under the shirt); Ultinova shirt 545 to 153, shorts 3177 to 337, vest 789 to 677;
Ultirex shirt 426 to 125, shorts 859 to 177, vest 466 to 82. In pictures the Ultipaw outfit sits where it should, collar
at the neck, back and thighs covered, the vest over the shirt; the Ultinova and Ultirex outfits likewise, the Ultinova's
mane and the Ultirex's dorsal spikes through them (the avatars' own parts).

What did it, in order of weight:
- Placement (My Avatar 0.9.10, Orbiters Toolkit 0.3.24). The Ultipaw's armature stands 8 cm above the Masculine Canine's
  on the same body (hips, spine and legs; neck 3 cm, shoulders 1 cm). My Avatar aligned the outfit to it, and its line-up
  with the original base did nothing: the original imports without a humanoid avatar, so the preview had no hips. Fitted
  onto the original's armature bone by bone, the Ultipaw shirt went from 203 vertices under the body to 46.
- Coverage after the cloth fit. The cloth fit keeps what came through the fabric as authored, and since 0.6.0 took the
  place of the different-base passes: clothing made for another body kept all its clipping. Clothing over 10 % of which,
  near the skin, lay more than 5 mm under the source as authored (Ultipaw 30 to 43 %, Ultinova 14 to 66 %) is now covered
  by those passes after the cloth fit: Ultipaw shorts 1159 to 42, vest 1216 to 0 before the placement fix. A limb through
  its own sleeve or leg is covered too, away from the hems: Ultipaw shirt 46 to 3.
- The star pose. The coverage spread the thighs by 20 degrees on the staged copies; the FishingOutfit's shorts are skinned
  to the hips down the thighs (2062 of their 6018 thigh-weighted vertices under half), so their inner legs stayed where
  the spread thighs were and the thighs came back through them: 251 vertices, 22 without the spread. Thighs are spread
  now only when they meet (the ThiccWiker's: 31 points within 1 cm facing each other; the Ultipaw's: none, once the
  hundreds of vertices its crotch gathers into one point on the middle are left out).
- The head left out of the cloth fit's unreached-skin guard: on the Ultirex 2 to 3 % of the skin "under" the shirt was the
  muzzle by its collar, and the cloth fit gave way to the projection passes.
- The target fitted as it shows (shapes it does not follow at their weight): on the replayed Ultinova outfits the
  turtleneck clips less (218 to 183 samples at rest, 210 to 155 with the shapes), the sweater and the tank top slightly
  less at rest, the Classy pants' motion check counts more skin through (441 to 708 points), the chain 4584 to 4642.

Tried and rejected: covering skin through the fabric on the torso as well (any panel over the skin it came through): the
Ultinova shirt's hem was pulled over the crotch like a leotard and the Ultipaw collar pushed out into a turtleneck. Limbs
only, farther than 3 cm from a hem.

The other replayed cases are unchanged (geometry identical; engine times 10 to 15 % higher in that run for every case,
the untouched latex ones included: a cold cache of bodies laid onto each other and machine load). Tests: 102 of the
listed ReFit, Orbiters Toolkit and My Avatar classes through the stepped runner, the window run in its own log scope.

Found on the way: Orbiters Toolkit's `HiddenAvatarCopy` of an object never saved (the replays' own hidden copies, for the
motion check) landed in the open scene and stayed there: 142 copies in the open scene after the day's runs, removed
(never saved). It stays in its preview scene now.

Still open: the Ultinova vest keeps 677 vertices under the body (around the mane and the collar) and 120 under the shirt,
the Ultirex vest 327 under the shirt;
garments are kept in layer order only with the coverage; the cloth fit's shape drapes stop after 48 passes with 50 to 300
fabric points still pushed.

## 2026-10-18: Speed, Motion Check, Inpainted Weights and Kept Fits (0.7.0)

`ReFitRegressionSuite` replays the 23 cases whose assets are in the project (Novabeast latex on the Hypernova, LunaVRC
Classy and Comfy on the Ultinova, the Rexouium jacket on the Ultirex, the hoodie, the FashionSuit pieces on the Marvii
edit, the jockstrap, the onesie and the authored FBX fixture), one per editor update, and lines two runs up
(`Compare`). "Before" is 0.6.0 on the same project (`Library/ReFitTests/regression/base_all.tsv`), "after" this release
(`opt5.tsv`).

Engine time over all cases: 303.4 s before, 159.0 s after (48 % less). Per case (s): catsuit 10.7 to 7.1, corset 14.6
to 5.7, panties 5.2 to 1.8, legs 6.7 to 3.0, arms 5.3 to 2.0, sleeve top 6.2 to 2.5, collar 5.2 to 1.8, turtleneck 11.3
to 5.7, Classy pants 14.4 to 10.3, chain 26.7 to 11.1, sweater 11.4 to 7.5, sweats 13.0 to 7.5, tank top 7.9 to 3.4,
Rexouium jacket 58.3 to 20.4, hoodie 12.9 to 9.0, suit jacket 14.8 to 8.8, suit pants 7.5 to 4.8, vest 21.6 to 14.3,
tie and bow tie 3.1 to 2.2, jockstrap 8.0 to 3.0, onesie 35.1 to 24.8. Where it came from, measured step by step:
the bodies laid onto each other kept between refits (2.3 s per Novabeast piece after the first); the cloth drape looking
for covered skin among the covered triangles only (chain 20.8 to 11.0 s: 162 covered skin points behind 6 cm searches
through the whole body); the coverage regularization re-testing only the limits whose groups moved (vest 20.2 to 14.2 s,
onesie 33.0 to 24.7 s, identical output); struct query filters over cached face normals; a quickselect median in the
hierarchy build; the registration's three axes solved together in parallel.

Geometry at rest and with shapes is unchanged or better on 20 cases (sleeve top 55 to 44 samples over 3 mm, collar 60 to
50, catsuit shape lag 300 to 284). The Classy chain went from 6775 samples over 3 mm to 4584: its links now turn with the
skin (capped at 30 degrees; uncapped, 1043 triangles flipped). A few counts moved by a handful of samples in either
direction (collar with shapes 68 to 78, Classy pants with shapes 205 to 210, sweats with both shapes 28 to 50, the
worst points unchanged): the samples are signed by the nearest body face, and the new hierarchy layout breaks distance
ties differently; the fits themselves were checked identical where the path did not change (the sweats' fit vertex by
vertex). The onesie, fitted by the different-base passes, moved the same way (1164 to 1249 over 3 mm, both badly
clipped: it is a body far from its base).

The Rexouium jacket on the Ultirex is the change worth seeing. 0.6.0 refused the registration (68 % of the jacket
disagreed with the skin met along the source normal: the Ultirex's feathers) although it laid the source within 0.7 mm
(95 % within 8.8 mm), and fell back to the different-base passes: 2337 spikes over 5 mm (72 mm), 9554 stretched
triangles, edges stretched 3.5 times at the 95th percentile, a torn collar and spiky shoulders in the renders. The
registration is now trusted where it reaches the target under the clothing: 12 spikes (10.8 mm), 961 stretched
triangles, edges 1.25 times at the 95th percentile, a whole collar and smooth sleeves front and back, in 20 s instead
of 58. Its samples over 3 mm read 121 to 227, but none of the 24 deepest is inside the body by winding number (10 of 24
before): they lie under the Ultirex's back feathers.

Skin weights inpainted (`inpaintSkinningChange`, on): with it off, the jockstrap's crouch clipping is 202 samples over
3 mm, on 158 (0.6.0: 188); the tank top's crouch with shapes 73 off, 65 on. Weight tears (a bone's weight jumping by
more than 0.35 along an edge) are back to 0.6.0's on the sweater (86) and tank top (23) once the Laplacian was made
the cotangent one (an earlier draft weighed each edge by an angle beside it); the jockstrap has 67 (51) and the jacket
20 (13). On a 150 by 60 tube with known ends the fill stays within 0 to 1, monotone, the same around each ring, in 163 ms
for 7800 unknowns.

In motion: on the jockstrap (Ultinova paw, skeleton-bound) nothing comes through with the arms posed; the steps and
the crouch bring 82 to 153 skin points through, up to 30 mm, and the crouch render shows the raised thighs swallowing
the pouch. The latex sleeve top has up to 9.5 mm at the chest and shoulders with the arms down or forward. A planned
shrink takes the points through over all poses from 199 to 126 (sleeve top) and 381 to 253 (jockstrap); it is
conservative by design (a move that takes skin through in another pose is shortened, never kept). The motion columns
of the replay are meaningful only where the clothing follows the avatar as built: the hoodie, the onesie and the suit
pieces are model files without their outfit's Armature Links, posed apart from the body (up to 915 mm).

Push out: on the turtleneck 264 fabric points inside the body went to 120 after 157 automatic brush steps (3 ms each);
the field over the piece (306 x 145 x 93 cells of 4.6 mm) took 13 s to build until the border cells' search for the
skin went parallel and bounded (4 s), and is now built on a worker thread (the brush starts in 35 ms).

Tests: ReFit's ReFitQueryAndRigidTests, ReFitWeightInpaintingTests, ReFitSyntheticTests, ReFitPlacementTests and Orbiters
Toolkit's RefitKeptFitsAndShrinkTests (kept fits, the build's pick-one menu with VRCFury's toggles, the body shrink
following the clothing's toggle on a build copy), RefitRecordsTests and RefitBuildTests: 49 passed. Deterministic suite
(stepped runner): 86 passed, 2 opt-in scene/VRCFury checks skipped, the window run test passing in its own log scope.
The result page's new cards were captured in a hidden window on a refit staged in a preview scene
(`ReFitWizardPreview`).

## 2026-10-16: Prefab Outfits, Body Registration and Cloth Fit (0.6.0)

Three reports: VRCFury outfits had to be unpacked and then "freaked out" once refitted; the Novabeast latex clothing
clipped a lot on the Hypernova; the LunaVRC Novabeast clothing (Classy, Comfy) looked poor on the Ultinova.

The freak-out had four causes, all fixed: the refit unpacked the outfit prefab to rebuild the armature; it pointed the
outfit's one VRCFury Armature Link at the refitted part's new armature, unlinking the other parts; it rebound the other
parts' bones onto the new armature without their bindposes (the Ultinova's custom model has its forearms 21 mm off and
its breast bones turned 180 degrees, so they bent there); and it gave the clothing the body's weights on the base's
fluff and tail physics bones. `ReFitPrefabOutfitValidation.Run` (the Ultinova custom model, the Classy prefab, Turtle
neck and Dress Pants refitted) reports the prefab still connected, the untouched Chain moved 0.00 mm, and one link per
armature with one skinned user each, with and without an offset armature. A deterministic check refits the v2 fixture's
clothing as a model prefab instance and finds it still packed.

Outfit replays (`ReFitCaseValidation`, at rest; "before" is the 0.5.10 path on the same cases, `registerBodies=false`):

| Case | Spikes over 5 mm | Clipping samples over 3 mm | Shape lag over 3 mm | Reversed triangles | Engine |
| --- | --- | --- | --- | --- | --- |
| Latex catsuit, Hypernova, five shapes | 422 (66 mm) → 45 (15 mm) | 166 (27 mm) → 257 (15 mm) | 117 (176 mm) → 73 (32 mm) | 137 → 2 | 17.0 → 11.2 s |
| Turtle neck, Ultinova | 810 (100 mm) → 354 (32 mm) | 331 (26 mm) → 223 (56 mm) | 179 (16 mm) → 42 (7 mm) | 75 → 86 | 2.5 → 11.7 s |
| Sweater, Ultinova | 720 (62 mm) → 193 (31 mm) | 194 (17 mm) → 113 (27 mm) | 234 (24 mm) → 71 (13 mm) | 197 → 90 | 25.2 → 12.2 s |

The other cases after: latex corset 74 spikes, 467 samples over 3 mm (the deepest, 16 mm, under the tip of the
Hypernova's chest fluff, which lies over the corset's top);
panties 0 and 136; legs 0 and 154; arms 0 and 11; sleeve top 18 and 54; collar 56 and 59; dress pants 183 and 136;
sweats 180 and 28; tank top 123 and 81. The Classy chain went from torn (edges stretched up to 134 times, 2666 reversed
triangles) to whole (0 spikes, no stretched or reversed triangle): proximity welding had fused its 91 touching links
into two pieces, and now joins only vertices on open edges. Every case lays the bodies onto each other with at most
0.1 % of the skin under the clothing out of reach.

The catsuit has more shallow clipping samples than before (166 to 257 over 3 mm) at half the depth, mostly the
Hypernova's wrist and ankle fluff, which the Novabeast has no counterpart for; the deepest turtleneck samples lie inside
the Ultinova's chest fluff at the front of the neck, and the chain's inside the mane. In the renders the catsuit's
neckline, shoulders and V stay clean with all five shapes on, and the Classy and Comfy pieces show no tenting or tears.

FBX fixtures: the sculpted body B reaches up to 90 cm out of the base's surface. 8 % of its skin under the clothing is
out of the registration's reach, so the fit falls back to the earlier passes (2 % limit): 8.4 mm generated to expected
(at most 10 mm), as before. Tried and left out: a pull of the target's skin back onto the source in the registration
(13.4 to 12.8 mm on the fixture, and skin patches on the catsuit's shoulders with all shapes on), and leaving skin near
open fabric edges out of the drape (no change on the fixture).

Deterministic suite (stepped runner): 86 passed, 2 opt-in scene/VRCFury checks skipped, and the window run test failed
only for want of a log scope; run inside one, it passes. Orbiters Toolkit: AttachmentTests and AttachmentVolumeFitTests
28 passed; ClothingCoverage, FitCheck, RefitBuild and RefitRecords 44 passed.

## 2026-10-11: Different-Base Drape (onesie on the ThiccWiker: chest and rear)

The reported onesie still showed the ThiccWiker's breasts and the gluteal crease. Three causes: the target's flat chest
left inside the added breasts was matched and covered instead of the breasts; skin far larger than the base's had no
coverage support beyond 8 cm; and the fit followed the target's folds (the crease, behind the knees) into pleats
crossing the fabric itself. With "Placed by hand" only:

- `MeshSnapshot.HideEnclosedSkin`: skin enclosed in another part of the target body is left out of every query.
- `ReFitDrape`, after the coverage repair and on every transferred frame: target skin whose counterpart on the source
  was under the onesie (fold walls and skin without a counterpart take the decision around them; head skin, fluff
  through the fabric and the base's tail do not drive it) pushes the fabric out over it; the push spreads like cloth.
  Before it, fabric crossing itself where it did not as authored is relaxed (the two legs pressed together excepted),
  and fabric pulled into a fold lifts out of the body to span it.

| Onesie at rest | Before | After |
| --- | --- | --- |
| Skin showing through, chest and rear | breasts (850 + 830 vertices), crease | none in renders; the drape reports 2 left |
| Clipping samples over 3 mm | 1023 (39 mm) | 1634 (72 mm), 594 of 697 vertices under the fluff (mane, chest tuft) |
| Reversed triangles / spikes over 5 mm | 2622 / 2056 | 1520 / 1098 |

Making the top of the crease less flat (a reported request) was tried and left out: weaker bridging or spreading changed
nothing visible, lower primary smoothing showed the base tail's outline as a panel, and sinking fabric that floats over
the crease into it narrowed the back and tore the collar while barely deepening the crease. The onesie's tail-opening
panel has vertices 4 to 8 cm apart there; it floats 3 to 7 cm over the crease and can only span it.

The clipping count rose because fabric lifted over larger breasts and buttocks now lies under the larger fluff, which
covers it; the deterministic onesie check (at most 1250 samples) fails on it and was left as is. The crouched pose
still shows skin behind the knees, as before. The jockstrap replay ("Yes, it was made for it") is unchanged to the
digit. Deterministic suite: 77 passed, 2 opt-in skipped, the onesie count above failed, and the layered-hem coverage
check failed until the bridging lift followed the body's normal (it passes now).

## 2026-10-09: Fit Default for Underwear, and the ReFit Window (0.5.8)

Underwear and swimwear are now clothing by name and fit snug (tightness 0.93) like the body clothing the gravity detection
finds; the reported jockstrap used to get the accessory default (0). Replayed with
`ReFitCaseValidation.Queue("jockstrap", "snug", true, "fit", "tightness=0.93")` and `"loose"` with `"tightness=0"`
(renders under `Temp/ReFitTests/cases/jockstrap-snug-*` and `jockstrap-loose-*`, which an editor restart clears):

| Jockstrap on the Ultipaw | Loose (before) | Snug (now) |
| --- | --- | --- |
| Rest | 4 samples, 7.2 mm | 4 samples, 7.2 mm |
| Spread | 0 samples, 1.1 mm | 0 samples, 1.5 mm |
| Crouched | 160 samples, 16.6 mm | 154 samples, 16.6 mm |
| `orbit muscles` at 100, rest | 778 samples, 24.5 mm | 799 samples, 24.3 mm |
| `orbit muscles` at 100, crouched | 1287 samples, 36.5 mm | 1130 samples, 36.5 mm |
| Engine | 2.0 s | 5.2 s |

The renders look the same at rest; the muscle shape still swallows the straps in the gluteal fold either way (below).

Loose one-pieces stay out of the name list. The reported onesie fitted snug had about a tenth less clipping (rest 935
samples vs 1023, spread 829 vs 928, crouched 2011 vs 2349) but deeper worst points at rest (46.5 mm vs 39.2 mm) and took
179 s instead of 23 s (deformation 84 s instead of 12.6 s, the `VVorthy` transfer 93 s).

Spikes at the hips (snug jockstrap): the window's after picture showed the waistband's ends at both hips jagged. Close-ups
at 1600 px from three-quarter and side, rest and crouched (`Temp/ReFitTests/spikes/before-*`, `after-*`, `compare-*`)
showed real geometry, not z-fighting: folded flaps along the band's lower edge and horns when crouched. A handful of
waistband vertices (402, 554, 353, 570 and their rim twins) moved 15 to 20 mm while their neighbours moved 3 mm, edges
stretched up to 23 times. The surface guard did it. Its samples on the band's 12 to 21 mm long edges sag into the hips
already on the Winterpaw as authored (up to 7.4 mm, 2.7 mm on average) and 1 to 2 mm deeper on the Ultipaw; the guard
treated all of it as clipping, could move only the few corners where the body grew enough, and pushed those out on each
of its six iterations. Turning the guard off removed the spikes and changed no clipping count. The guard now restores
each sample's authored depth instead of lifting it out of the body, and lifts a sample only when the corners it may move
hold at least half of it.

| Jockstrap, snug, rest | Before | After |
| --- | --- | --- |
| Vertices moved over 5 mm unlike their neighbours | 11 (worst 15 mm) | 0 (worst 3.6 mm, the pouch's folded bottom) |
| Edge stretch, max | 23.0 | 4.6 |
| Clipping rest / spread / crouched | 4 / 0 / 154 samples | 4 / 0 / 156 samples |

The reported-jockstrap test now also requires no such spike at rest and edges stretched at most 8 times. Loose and
balanced fits never ran the guard here (no spikes either way). The real hoodie replays and the clearance checks that run
the guard at the same strength (hem bounds, detached islands) still pass.

Window defaults, on the same fixtures in preview scenes: on the ThiccWiker wearing the onesie, the active body shapes found
under it are `VVorthy - normal fix - Reverted` (it moves 9564 body vertices, up to 80 mm) and not `Claw.short` (its claws
are more than 3 cm from the onesie). The jockstrap and a bodysuit are clothing by name; a bracelet, brass ring, zebra tail
or the onesie are not.

The window was checked in hidden copies (`orbiters_editor_window`) against My Avatar and the Logger: neutral greys,
16 px cards, the #00DA6D primary with 8 px corners and white text, pill chips, flat buttons that dip on press. The
before/after stage reuses the before pictures' framing for the after pictures, so the halves line up.

Deterministic suite (reflection runner, one case per editor update): 79 passed, 2 opt-in scene/VRCFury checks skipped, none failed; the reported jockstrap now runs snug (rest 4 samples, spread 0, crouched 154) and the onesie loose as before (rest 1023, 39.2 mm). Orbiters Toolkit refit tests (ClothingCoverage, FitCheck, RefitBuild, RefitRecords, AttachmentVolumeFit): 47 passed.

## 2026-10-09: Crotch and Different-Base Fit (reported jockstrap and onesie)

Two user reports replayed with `ReFitCaseValidation` on transform-only copies in preview scenes (private assets under
`Assets/ReFitCases`; renders, CSVs and reports under `Temp/ReFitTests/cases`, not to be committed or published):

- A jockstrap made for the Winterpaw, refitted onto an Ultipaw like the wizard does ("made for another avatar base",
  "Yes, it was made for it", armature replaced, `orbit muscles` transferred). The two bodies are within 4 mm at rest
  around it, but the Ultipaw gives the groin and the hips' sides to the thighs where the Winterpaw gives them to the hips.
- A Wickerbeast onesie refitted onto a ThiccWiker with the different-base coverage ("Placed by hand"), the
  ThiccWiker's always-on `VVorthy - normal fix - Reverted` shape transferred and mirrored at 100.

Clipping counts clothing vertices and triangle centers outside the authored body that end over 3 mm inside the target
body (worst depth, solid-angle confirmed); poses turn the thighs out 35 degrees ("spread") or raise them 75 degrees with
bent knees ("crouch") on every copied rig.

| Case | Before | After |
| --- | --- | --- |
| Jockstrap at rest | 5 samples, 7.2 mm; edge stretch P95 2.21, 41 reversed triangles | 4 samples, 7.2 mm (the unfitted jockstrap clips there too); P95 1.22, 66 reversed in the pouch's folded bottom |
| Jockstrap spread | 487 samples, 28 mm; pouch shredded | 0 samples, 1.1 mm |
| Jockstrap crouched | 916 samples, 65 mm | 160 samples, 16.6 mm |
| Jockstrap weights | blotches of thigh weight over the hip-weighted pouch | smooth hips-to-thigh gradient, 0.3 % on the other side's leg |
| Onesie at rest | buttocks, inner thighs and back of the knees bare; 98 mm deep | 1023 samples (thighs pressing together, tail opening), 39 mm |

Causes found: skin-facing clothing faces matched to far surfaces (the inside of straps and waistbands bound 10 to 15 cm
away, so they lost the body's shapes); hard dominant-weight regions refusing the hips' sides and a re-weighted buttock;
nearest-point matching pulling a grown buttock's clothing into the gluteal crease; skin weights blended or rejected per
vertex (discontinuous thigh weight tore the pouch apart in poses). Matching with the thighs spread was evaluated and
left out: rest and pose clipping were unchanged for the onesie, the jockstrap's muscle transfer clipped more (1117 vs 873
samples), and a pose pairs clothing with skin it does not cover at rest when the two are weighted differently.

Remaining: with `orbit muscles` at 100 the Ultipaw's thighs and buttocks grow into each other and swallow the straps in
the gluteal fold (778 samples); the ThiccWiker's breasts show through the onesie's chest; the onesie's tail opening
widens over the much larger buttocks.

## 2026-09-10: Closed Tubular Accessories

Validated with Unity 2022.3.22f1 via MCP and offscreen Unity camera renders. No desktop input was used and
no live accessory was reset or assigned a generated mesh. Private PNGs and geometry reports stay under
`Temp/ReFitTests/accessories`; they must not be committed or published.

- The deterministic suite passed 64 checks, skipped 2 opt-in scene/build checks, and failed none. Both authored
  FBX fixtures and the existing Hoodie skinning, staging, clearance and lifecycle checks passed.
- Standalone compilation passed with other Orbiters/project assemblies excluded.
- The runtime guard rejects severely stretched, collapsed or locally folded tube geometry before service
  application. An excessive-expansion fixture checks that this is an error, not a successful result.
- New public fixtures reproduce the opposite-face normal-binding bug on two equal-size closed rings. They
  check analytic expansion, thickness, zero-field identity, translated/rotated/3.57x-scaled inputs, open-sleeve
  rejection, the disable switch, complete engine output, different A/B default radii and repeated shapes within a batch. Final triangles
  are checked at 0/25/50/75/100%, with independent crossing/coplanar intersection and volume-check self-tests.
- Private output passed a Unity serialized-mesh round trip. All 24 authored glowstick shapes individually retain
  their original world geometry within 0.001 mm with generated shapes disabled; skin weights match. The Hoodie's
  authored shapes have 0.009156 mm original-to-output pose-baking drift, identical with the feature on/off.
- All 24 components of the private glowstick mesh are detected. Primary maximum edge ratio is 1.043. At full
  muscles it is 2.488 rather than the prior 66.615; 148 triangles still exceed 2x edge stretch around the strongly
  changing lower legs. These are reported, not hidden. There are zero orientation reversals, degenerate faces,
  or within-ring self-intersections at all five sampled weights.
- Separate rings intersect in the original asset (18 triangle pairs). At full muscles there are 11 pairs,
  including four newly intersecting triangle pairs. This is not a claim of collision-free inter-ring packing.
- Independent nearest-surface checks include vertices and triangle centers. Suspected >1 mm crossings are
  cross-checked with solid-angle winding: zero newly outside-to-inside crossings were confirmed for the
  glowsticks. Collapsed/internal body polygons can give misleading nearest-face normals; candidate counts and
  pre-existing interior samples remain in the report. This finite sampling is not a continuous collision proof.
- Front, three-quarter, arm, leg and rear-shoulder PNGs were inspected against original and previously generated
  geometry. The previous shoulder spikes/ribbons are absent and the rings remain tubular. Pre-existing body
  occlusion remains visible; this solver does not repair the accessory's original fit.
- The live Hoodie is tested from its MCB-stored original mesh and pose on a transform-only copied avatar.
  Zero Hoodie components are classified as closed tubes. With the feature enabled/disabled, all output vertices
  and shape frames agree within 0.001 mm. A rear-triceps clipping spot is visible and unchanged; no claim is made
  that this accessory fix resolves the existing Hoodie clearance limitation.

The isolated replay must preserve `assetRenderer` as a descendant of its copied `targetAvatar`. A standalone
copy changes ReFit's intentional staging policy and is not an equivalent MCB regression test.

### Performance

Paired engine-only trials in off/on/on/off order, without rendering, file saves or scene application:

| Requested shapes | Previous policy | Tube preservation |
| --- | ---: | ---: |
| 1 | 4.05-4.18 s | 4.22-4.47 s |
| 7 (MCB's available body/face selection) | 10.58-10.88 s | 10.97-11.10 s |

The single-shape muscle delta exactly matches its result in the seven-shape batch. This is a quality fix with
a modest additional cost, not a general speedup. Closed-tube topology/centerline analysis is shared across
shapes within a run; no native binary or GPU dependency was added.

### Reproduction

The public regression remains part of `ReFitDeterministicTestRunner.RunOrThrow()` / `RunBatchMode()`.
`ReFitTubeTests.RunOrThrow()` runs it separately without private assets. In the configured private scene, call:

```csharp
Orbiters.ReFit.Editor.Tests.ReFitAccessoryValidation.RunGlowsticks();
Orbiters.ReFit.Editor.Tests.ReFitAccessoryValidation.RunHoodie();
Orbiters.ReFit.Editor.Tests.ReFitAccessoryValidation.BenchmarkGlowsticks();
```

These explicit private entry points require MCB, the named local accessories and graphics support. They copy
transforms/mesh references rather than instantiating arbitrary avatar behaviours. The default suite does not
depend on these private entry points. Source assets, bones and live blendshape weights are not replaced.

## 2026-09-05: Architecture and Performance

Validated in Unity 2022.3.22f1 through MCP, without desktop input. No live user avatar was refitted or reset.
Private assets were instantiated as disposable test objects. Output images/geometry remain local under `Temp`.

## Final Checks

- Deterministic suite: 62 passed, 2 skipped, 0 failed.
- Both authored FBXs passed; v2's inserted joint now reproduces v1's base vertices and transferred deltas within
  1 mm. The pre-existing source-joint snapping error was isolated from the performance changes before fixing it.
- Real local Hoodie checks cover target-space follow-up transfer, projected weights, armature links, clearance,
  seam/triangle behavior and leaf helpers. The public three-argument service coroutine applies multiple shapes
  and persists the output. A null completion callback no longer prevents application.
- Lifecycle checks cover abandoned staging, cancellation before bake, late cancellation from progress,
  completion-callback errors, failed armature application and prefab connectivity restoration on undo.
- Cache/input checks cover unchanged reuse, changed smoothing, changed shape content at identical counts,
  primary-slider changes and native same-count mesh edits.
- Main-source standalone compilation passed with other Orbiters/project references excluded.
- The XRay adapter's external-toggle registration check passed.

The two explicit skips are the selection-changing VRCFury test-copy build and active-scene Hoodie state check.
They are not counted as passing. Full MCB version application, fresh-project UPM resolution and other Unity/
operating-system versions were not exercised. The MCB API contract test is not a substitute for its full UI flow.

## Performance

Two paired repetitions alternate reference/current execution order, using the same captured settings and
disposable inputs. Times below are engine-only, excluding scene application, saved assets and debug copies.

| Settings | Shapes | Reference | Current |
| --- | ---: | ---: | ---: |
| API defaults | 1 | 6.48-6.71 s | 3.16-3.28 s |
| API defaults | 4 | 12.61-12.92 s | 5.13-5.17 s |
| Current local wizard clearance settings | 1 | 19.07-19.79 s | 14.58-14.61 s |
| Current local wizard clearance settings | 4 | 29.44-30.81 s | 22.15-23.05 s |

The four-shape sample is one muscle shape and three available visemes, not four full-body deformations.
The stronger wizard settings use six surface-guard iterations and three edge samples. This workload remains
expensive; the result is a reduction, not an instantaneous fit.

For the paired experiment, the reference engine/clearance code came from the pre-change revision, with only
temporary class renaming and ownership plumbing needed to run beside the new staging lifecycle. Both used
the current low-level BVH/staging helpers, so these numbers isolate engine/clearance savings, not every change.
The reference code was removed afterward. Separate binary geometry recorded before implementation also
matched the optimized default-settings output with zero vertex/shape-delta drift.

All paired geometry comparisons passed the 0.01 mm limit. An experimental BVH bounds-only update was rejected
because it produced measurable drift. No native binary, GPU backend or approximate projection was retained.
Earlier unpaired runs varied with editor/system load; do not compare a historical slow run with a selected
fast run to claim a guaranteed speedup.

## Hierarchy and Visual Audit

The generated Hoodie contains one armature and one Hips root, with 27 deforming bones rather than the target's
whole 95-bone body skeleton. Target-derived spine/chest/shoulder/arm chains are connected. Clothing-only ChestUp
is under Chest and carries the preserved hood and string chains; it is not a second parallel torso.

Forearm leaf helpers point to the target wrist positions, approximately 0.2362 m away. Thigh helpers use the
target shin positions, approximately 0.4426 m away, not the feet. Original hood/string tail lengths are
preserved. These helper transforms do not appear in the skinning bone list. Debug copies have internal bone
references, and the stage-by-stage report includes every transform path, position, rotation and parent distance.

The original left/right forearm weight totals of approximately 146.6 become approximately 152.9, with affected
vertex counts changing from 169 to 200. Upper-arm totals remain around 143-144. The audit also records complete
original/target/generated influence bounds, rather than treating nonzero totals as sufficient evidence.

Four offscreen views were inspected for the raw-FBX fixture, including a run with the open wizard's exact
clearance settings. Full-muscles shoulder clipping remains visible. The optimized geometry matches the
reference; this work must not be described as fixing that remaining fitting limitation. The fixture's imported
pose is not a replay of the user's manually positioned live garment.

## Authored Result Accuracy

The v2 forward base surface distance measured mean 8.673 mm, P95 32.223 mm, maximum 293.956 mm; the shaped result
measured mean 8.792 mm, P95 32.662 mm, maximum 279.491 mm. Reverse distances are larger (base mean 53.453 mm,
maximum 1.0529 m). The separate authored result has different coverage; report both directions rather than
claiming a globally submillimeter reproduction. Existing thresholds were tightened, not relaxed to pass v2.

Before the inserted-joint pose fix, v2's forward base mean was about 78.5 mm. The fix removes that additional
armature-induced error; the v1/v2 equivalence assertion is much stricter than comparison to the independently
authored reference surface. Remaining coverage/outlier errors warrant separate geometric investigation.

## Reproduction

Use the README entry points. Detailed local evidence is in `Temp/ReFitTests/latest.txt`,
`Temp/ReFitTests/standalone/result.txt`, `Temp/ReFitBenchmarks/paired-defaults.txt`,
`Temp/ReFitBenchmarks/paired-wizard-settings.txt`, and the `hoodie-audit` / `hoodie-wizard-settings` directories.
Do not commit those private artifacts or overwrite an independent baseline on the optimized revision.
