# Architecture of the Custom Gauntlet UI and 3D Preview

> Part of the DWDN agent guide. See [AGENTS.md](../../AGENTS.md) for the entry point, build commands and the topic index.

The loadout and class selection screen in DWDN replaces the standard Bannerlord spawn screen.

```mermaid
graph TD
	MissionView["DWDN_SelectionMissionView (ViewOrderPriority=20)"]
	GauntletLayer["GauntletLayer ('DWDN_ClassSelection')"]
	VM["DWDN_ClassSelectionVM (ViewModel)"]
	Preview["DWDN_CharacterPreview (Автономный 3D-рендер)"]
	CustomCam["MissionScreen.CustomCamera"]

	MissionView --> GauntletLayer
	MissionView --> VM
	MissionView --> Preview
	Preview --> CustomCam
	VM -->|Data Binding| GauntletLayer
```

### 4.1. UI Component Stack
* **Display layer (`DWDN_SelectionMissionView.cs`)**:
  * Creates a `GauntletLayer` with `ViewOrderPriority = 20`.
  * Binds `DWDN_ClassSelectionVM` to the Gauntlet layout.
  * Intercepts mouse input to rotate the character.
* **ViewModel hierarchy**:
  * `DWDN_ClassSelectionVM` — the main window, switching between Duchies and classes.
  * `DWDN_DuchyItemVM` — Duchy selection buttons.
  * `DWDN_ClassItemVM` — class selection buttons inside a Duchy.
  * `DWDN_EquipmentSlotVM` — equipment slots (Helmet, Torso, Weapon 0..3, etc.).
  * `DWDN_ItemOptionVM` — the list of items available for the selected slot.

### 4.2. Architecture of the Isolated 3D Preview (LOTR / OMEE Pattern)
**HISTORY OF THE SCRAPCODE AND THE `0xC0000005` CRASH:**  
In early versions of the mod, changing the class called `MultiplayerMissionAgentVisualSpawnComponent.OnMyAgentVisualSpawned` or a direct `agentVisual.Refresh(...)` on the native TaleWorlds pedestal.  
Because the native C++ thread of `Engine.dll` was playing the pedestal idle animation on the very same millisecond tick, destroying the skeleton caused a fatal memory access violation (*Access Violation 0xC0000005*).

**THE CANONICAL SOLUTION (Class `DWDN_CharacterPreview.cs`):**
1. Complete abandonment of hooks into the native `MultiplayerMissionAgentVisualSpawnComponent`.
2. Creation of an isolated visual agent:
   ```csharp
   AgentVisualsData data = new AgentVisualsData()
	   .ActionSet(actionSet)
	   .Equipment(equipment)
	   .BodyProperties(bodyProperties)
	   .Frame(anchor)
	   .ActionCode(idleAction)
	   .Scene(Mission.Current.Scene)
	   .PrepareForNativeMeshOptimization(true);

   _visual = AgentVisuals.Create(data, "dwdn_preview", false, false, false);
   ```
3. Allocation of an independent camera:
   ```csharp
   _camera = Camera.CreateCamera();
   _camera.SetFovVertical(0.785f, Screen.AspectRatio, 0.1f, 1000f);
   MissionScreen.CustomCamera = _camera;
   ```
4. When the menu closes, `MissionScreen.CustomCamera = null`, and `_visual.Reset()` safely releases the C++ memory. **Result: 0 engine crashes.**

### 4.3. Active Native-Pedestal Mode in `DWDN_SelectionMissionView` (`PeerVisualsHolder` + `MountAgentVisuals`)
In the current production implementation (`DWDN_SelectionMissionView.cs`), the UI updates the native pedestal puppet directly through `MissionPeer.GetVisuals(0)` (`PeerVisualsHolder`) instead of switching `MissionScreen.CustomCamera` to `DWDN_CharacterPreview`:
* **Two separate `IAgentVisual` entities at the same `MatrixFrame`:** `MultiplayerMissionAgentVisualSpawnComponent.SpawnAgentVisualsForPeer` creates `PeerVisualsHolder.AgentVisuals` (human) and `PeerVisualsHolder.MountAgentVisuals` (horse) at the exact same ground `frame.origin`. The rider sits in the saddle solely because both skeletons play the synchronized mounted idle action (`hero_mount_idle_anim`, e.g. `act_vlandia_mp_vanguard_mount_idle`).
* **Mandatory mount lifecycle rules (`UpdatePedestalVisual` & `RotatePedestal`):**
  1. Never call `myPeer.GetAgentVisualForPeer(0)` alone when refreshing the pedestal — always read `PeerVisualsHolder holder = myPeer.GetVisuals(0)` so `holder.MountAgentVisuals` is accounted for.
  2. When switching to foot (`string.IsNullOrEmpty(selection.HorseId)`), immediately hide and defer-destroy any existing mount (`mountVis.SetVisible(false); mountVis.ResetNextFrame(); holder.SetMountVisuals(null);`) before setting `act_walk_idle_unarmed` on the human; otherwise the foot soldier stands inside the horse at `frame.origin`.
  3. When a horse is selected, reuse `holder.MountAgentVisuals` if `(horseId, harnessId)` already match (preventing random coat color re-rolls on weapon/armor clicks), or recreate it via `Mission.Current.AgentVisualCreator.Create(...)` + `holder.SetMountVisuals(newMount)`, and synchronize both skeletons to the mounted idle action at the same animation channel parameter with `TickAnimationsAndForceUpdate`.
  4. Accumulate yaw in `_pedestalYaw` and apply orthonormal base rotation + individual `GetScale()` to both `AgentVisuals` and `MountAgentVisuals` when rotating with `A`/`D`.
