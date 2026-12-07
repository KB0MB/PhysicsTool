# BotW chest map data audit

Read-only audit dated 2026-11-29 of the user's Wii U base/update/DLC and
merged Switch resources, including loose maps and map entries in Pack archives.
These counts include repeated versions of placements, not unique in-game chests.

## Scope and findings

- 1,401 map resources inspected; 5,042 chest records; 39 actor packs read;
  zero parsing or validation errors.
- Fixed contents are stored in `!Parameters/DropActor` (5,027 records).
  No chest record uses `ItemName`.
- `!Parameters/DropTable` occurs in 1,011 records, all `Normal` in this dump.
  It can coexist with `DropActor`; the editor must preserve both.
- The 15 records without `DropActor` are repeated versions of three
  `TBox_Field_Gamble` placements in H-8. They have `DropTable=Normal`,
  `UniqueName=box1/box2/box3`, and BasicSig links. Their actor AI is
  `GambleTreasureBox`. Do not synthesize fixed loot for them. Their ActorLink
  uses `DropTableUser=Dummy`, so the placement's table name alone does not
  establish random-loot probabilities or event behavior.
- All 5,042 records have `EnableRevival`, `IsInGround`, and
  `SharpWeaponJudgeType` parameters plus `SRTHash`. Revival is false in the
  inspected records; buried is true in 797. SharpWeaponJudgeType values are
  0, 2, 3, and 4; this audit does not assign unverified enum meanings.
- Other observed fields include OnlyOne, IsHardModeActor, FieldBodyGroup,
  UniqueName, IsLazyTraverse, StartNoDraw, NotUseForStats, IsIchigekiActor,
  NoAutoDemoMember, and SyncLink/BasicSig/StackLink/FixedCs links. Preserve
  unknown fields, types, links, and map-level data when editing contents.
- Real chest profiles are `MapDynamicActive`, not `TreasureBox`.
  ActorInfo's `tag9dc91bb3` is CRC32(`TreasureBox`). ActorLink's AIProgramUser
  identifies `TreasureBox` or `GambleTreasureBox` in the inspected packs.
  `OctObj_Stone_TBox` is a Bullet-profile projectile, not a treasure chest.
- Shared `TBox.bgparamlist` has no fixed DropActor/ItemName loot default.

## Reported example

`TBox_Field_Stone`, I-4 Dynamic, hash `49c0baa8`:

- DropActor: `PutRupee_Silver`
- EnableRevival: false
- IsInGround: false
- SharpWeaponJudgeType: 0
- SRTHash: 381703693

The duplicate empty Contents field was an editor bug: it was bound to the
invented path `!Parameters/ItemName`. Contents now edits the existing
DropActor directly. Missing fixed contents are offered only for chest actors
without table/scripted loot. Existing unknown fields are not silently deleted.

## Verification

- All 5,042 native bindings checked against the corrected document model.
- 849 real maps received an in-memory loot edit; all other data was compared
  semantically, and undo restored the original map bytes exactly.
- Regression checks cover big/little endian, Yaz0/plain files, new/custom
  chests, the reported stone chest, gambling chests, non-chest projectiles,
  undo/redo, and protected export roots.
- Headless UI check verifies one populated Contents (DropActor) input.
- No vanilla dump files were written. Machine-readable audit output is in
  the user's HKCL/ChestStudy-20261129 directory.
