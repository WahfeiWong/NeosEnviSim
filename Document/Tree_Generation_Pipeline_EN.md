# Parametric Tree Generation and Canopy Characterization

> NeosEnviSim v1.9.7.7 · Model documentation · This document reflects the current code base only
> Core implementation: `Components/GeometryTools/TreeGenerator.cs`, `LeafDistributor.cs`, `TreeGeometryProcessor.cs`

---

## 1 Overview

The pipeline consists of three stages that map "tree form parameters" to geometry and physical descriptors directly usable by microclimate, radiation and CFD simulations:

1. **Branch skeleton generation**: a three-dimensional branch skeleton is grown by recursive geometric rules and meshed into cylindrical pipes;
2. **Leaf-cluster distribution**: leaf-cluster meshes are scattered with area-weighted random sampling on the convex hull enclosing the skeleton, forming a complete foliage-and-branch detail model;
3. **Scale adaptation and canopy characterization**: the tree is scaled to the target height and crown radius, placed at the planting point, enclosed by a simplified closed canopy hull, and characterized by volume, projection area, leaf area, leaf area index (LAI) and leaf area density (LAD).

The design goals are **form controllability** (parameters map directly to height, crown spread, branching density and length decay), **reproducibility** (random processes controlled by explicit seeds) and **physical connectivity** (outputs feed Beer-Lambert transmission, the diffuse characteristic thickness and projection shading in the radiation model).

---

## 2 Recursive Branch Skeleton Generation

### 2.1 Initial Trunk and Recursion Rules

The skeleton starts from a single vertical trunk:

$$L_0 = \overline{S\,S'}, \qquad S' = S + (0, 0, H)$$

where $S$ is the trunk start point and $H$ the trunk height. With maximum recursion depth $D$, maximum branches per node $B$, per-level branching probabilities $DG_d$ and length multipliers $LG_d$ ($d = 0,1,\dots,D-1$), the recursion `RecursiveBranch(d, L)` is:

1. If $d \geq D$, stop;
2. Decide by probability $DG_d$ whether to continue: if $\xi > DG_d$ ($\xi \sim U(0,1)$), stop and do not record this branch;
3. Otherwise record the branch $L$ (at depth $d$) and generate $n_d$ child branches, recursing `RecursiveBranch(d+1, L_child)` for each.

Because the probability test precedes recording, only branches that continue are included in the skeleton; tree tips arise from depth termination. Larger $DG_d$ and $D$ yield a denser crown. If the $DG$ or $LG$ lists are shorter than required, they are padded with defaults ($DG$ 0.5, $LG$ 1.0); $DG_d$ is clamped to $[0,1]$ and $LG_d$ to a floor of 0.01.

### 2.2 Geometric Construction of Child Branches

Let the parent start and end points be $P_s, P_e$ and define the rootward reference vector

$$\mathbf{b} = P_s - P_e, \qquad \left\|\mathbf{b}\right\| = \ell_{\text{parent}}$$

With the depth-$d$ length factor $\lambda_d = LG_d$:

1. **Rotation circle**: in the plane through $P_e$ with normal $\mathbf{b}$, draw a circle centred at $P_e$ with radius
$$\rho_d = R\,\left\|\mathbf{b}\right\|\,\lambda_d$$
where $R$ is the branch spread coefficient satisfying $\tan\theta = R$;
2. **Base point**: take the point on the circle closest to the tree base reference $S$:
$$P_{\text{base}} = \arg\min_{\mathbf{p}\in\text{Circle}} \left\|\mathbf{p} - S\right\|$$
this choice biases children away from the root, producing a crown shape akin to gravitropic/phototropic constraint;
3. **Reference child**: the segment from $P_e$ toward
$$P_{\text{child}} = P_{\text{base}} - \lambda_d\,\mathbf{b}$$
4. **Uniform azimuthal distribution**: the number of children is
$$n_d = \max\!\left(1,\; \mathrm{round}\!\left(B\cdot DG_d\right)\right)$$
and child $i$ is obtained by rotating the reference child about the axis $\mathbf{b}$ through $P_e$ by $2\pi i / n_d$ ($i = 0,\dots,n_d-1$), giving equal angular spacing around the parent axis.

### 2.3 Child Length and Branch Angle

The construction yields the decomposition

$$\overrightarrow{P_e P_{\text{child}}} = \underbrace{\left(P_{\text{base}} - P_e\right)}_{\perp\,\mathbf{b},\;\|\cdot\| = \rho_d} + \underbrace{\lambda_d\left(P_e - P_s\right)}_{\parallel\,\mathbf{b}}$$

so the child length and the angle to the parent direction are

$$\ell_{\text{child}} = \lambda_d\left\|\mathbf{b}\right\|\sqrt{1 + R^2}, \qquad \theta = \arctan R$$

i.e. all children of a parent have equal length and the same angle $\theta$ to the parent, with length scaled by $LG_d$ relative to the parent. The overall skeleton scale is thus set by $H$ and the level-wise $LG_d$, while crown spread is set by $R$ and $DG_d$ — the two parameter groups act fairly independently.

### 2.4 Branch Radius and Meshing

The cylinder radius of a depth-$d$ branch (trunk $d=0$) is

$$r_d = \max\!\left(0.001,\; TR\cdot RD^{\,d}\right)$$

where $TR$ is the trunk radius and $RD\in(0,1]$ the radius decay factor. Each branch is converted by `Mesh.CreateFromCurvePipe` into a cylindrical mesh (circumference segments $PS$, flat end caps), appended and merged into one skeleton mesh `treeMesh`. All branch lines are also kept as the branch-line set for crown extents in the leaf-distribution stage.

Meshing is deterministic ($PS \geq 3$); only the recursion consumes random numbers, so a given seed yields a unique reproducible output.

### 2.5 Parameters and Geometric Meaning

| Parameter | Symbol | Unit | Default | Geometric meaning |
|:---|:---:|:---:|:---:|:---|
| Trunk Start | $S$ | m | (0,0,0) | Trunk root point |
| Trunk Height | $H$ | m | 3.0 | Trunk length; sets the fundamental height scale |
| Branch Spread | $R$ | — | 0.6 | Branch angle $\theta = \arctan R$ (≈31°) and relative child-length factor $\sqrt{1+R^2}$ |
| Recursion Depth | $D$ | — | 3 | Maximum branching levels |
| Max Branches | $B$ | — | 5 | Upper limit of children per node |
| Division Graph | $DG_d$ | — | 0.5 (per level) | Probability of continuing at level $d$; also sets the child count $\mathrm{round}(B\cdot DG_d)$ |
| Length Graph | $LG_d$ | — | 1.0 (per level) | Child-to-parent length multiplier at level $d$ |
| Trunk Radius | $TR$ | m | 0.1 | Trunk cylinder radius |
| Radius Decay | $RD$ | — | 0.7 | Level-wise radius decay factor |
| Pipe Segments | $PS$ | — | 6 | Cylinder circumference segments ($\geq 3$) |
| Seed | $Sd$ | — | 0 | Seed for branching draws; $Sd < 0$ generates a random seed |

---

## 3 Leaf-Cluster Distribution on the Canopy Envelope

The skeleton defines only branches; foliage geometry is needed around it. Rather than attaching leaves individually to branches, user-supplied leaf-cluster meshes (one or several, merged internally) are distributed over the three-dimensional convex hull of the skeleton, giving controllable crown foliage with few parameters.

### 3.1 Trunk Identification and Crown Skeleton Points

Among all branch lines, the one with the lowest midpoint $Z$ is taken as the trunk:

$$\text{trunk} = \arg\min_i \frac{Z_{\text{start}}^{(i)} + Z_{\text{end}}^{(i)}}{2}$$

Excluding the trunk, the start $\mathbf{p}_s$, end $\mathbf{p}_e$ and midpoint $\mathbf{p}_m = (\mathbf{p}_s + \mathbf{p}_e)/2$ of every remaining branch line form the point set $\mathcal{P}$ with $3(N-1)$ points ($N$ = total branch lines). These points span the crown skeleton and serve as the convex-hull input.

### 3.2 3D Convex Hull (Incremental QuickHull)

The convex hull of $\mathcal{P}$ is built incrementally:

1. **Initial tetrahedron**: take the $X$-extreme points $\mathbf{p}_{\min X}$, $\mathbf{p}_{\max X}$, find the point $\mathbf{p}_2$ farthest from that segment, then the point $\mathbf{p}_3$ farthest from the plane $(\mathbf{p}_{\min X}, \mathbf{p}_{\max X}, \mathbf{p}_2)$, forming a non-degenerate initial tetrahedron;
2. **Interior reference point**: the tetrahedron centroid $\mathbf{p}_{\text{int}}$ is used to keep all face normals pointing outward;
3. **Face–point assignment**: every non-tetrahedral vertex is assigned to the face on whose positive (outer) side it lies, entering that face's `Outside` set;
4. **Incremental expansion**: a queue of faces with outside points is maintained. For a face with outside points, take the farthest point $\mathbf{p}_f$; collect all faces visible from $\mathbf{p}_f$ into a visible set $\mathcal{V}$; edges shared by visible and invisible faces form the horizon; new faces are built from $\mathbf{p}_f$ and each horizon edge, oriented outward using $\mathbf{p}_{\text{int}}$, and orphaned outside points are reassigned to the new faces. Iterate until every face has an empty outside set;
5. **Output**: the hull faces are triangulated into a closed hull mesh.

This is the QuickHull algorithm (Barber et al., 1996) in its incremental 3D form, with expected complexity $O(n\log n)$; crown skeleton points are nearly convex, so usually one or two iterations suffice.

### 3.3 Area-Weighted Triangular Sampling

$N_c$ scatter points are generated on the hull surface by area-weighted uniform sampling (equivalent to the Grasshopper Populate Geometry strategy):

1. Compute the area $A_j$ of each triangle and the cumulative area array $A_{\text{cum}}$, with $A_{\text{total}} = \sum_j A_j$;
2. Draw $r \sim U(0, A_{\text{total}})$ and locate the selected triangle in the cumulative array (selection probability $P_j = A_j / A_{\text{total}}$), so the expected point density per unit surface area is uniform;
3. Generate uniform random barycentric coordinates inside triangle $(\mathbf{a}, \mathbf{b}, \mathbf{c})$: draw $u, v \sim U(0,1)$, reflect $(u,v) \leftarrow (1-u, 1-v)$ if $u+v > 1$, set $w = 1-u-v$, and take
$$\mathbf{p} = u\,\mathbf{a} + v\,\mathbf{b} + w\,\mathbf{c}$$

Sampling is controlled independently by the distribution seed $DS$; changing $N_c$ or $DS$ does not alter the skeleton.

### 3.4 Affine Placement and Random Scaling

With the leaf-cluster bounding-box centre $\mathbf{c}_{\text{leaf}}$ as source reference, a rigid-plus-scaling transform is composed for every scatter point $\mathbf{p}_t$ (equivalent to the Grasshopper Orient semantics): translate the reference to $\mathbf{p}_t$ and apply isotropic scaling about the reference plus three-axis rotation:

$$\mathbf{T}_k = \mathbf{T}_{\text{translate}}(\mathbf{p}_t - \mathbf{c}_{\text{leaf}})\cdot \mathbf{R}_z(\theta_z)\cdot \mathbf{R}_y(\theta_y)\cdot \mathbf{R}_x(\theta_x)\cdot \mathbf{S}(\mathbf{c}_{\text{leaf}}, s_k)$$

The scale factor $s_k$ is chosen as:

- fixed scale ($SF > 0$): $s_k = SF$;
- random scale ($SF = -1$): drawn uniformly in $[SR_{\min}, SR_{\max}]$ (default $[0.1, 3.0]$) with seed $SS$:
$$s_k = SR_{\min} + \xi_k\,(SR_{\max} - SR_{\min}), \qquad \xi_k \sim U(0,1)$$

Rotation angles are randomized per cluster (uniform in $[0, 2\pi]$ and a principal-axis tilt in $[0, \pi]$), so clusters do not align regularly on the crown surface. The transformed clusters are appended to the skeleton mesh, yielding the complete tree model with foliage.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Leaf Mesh | LM | — | — | One or several leaf-cluster meshes, merged internally |
| Cluster Count | $N_c$ | — | 500 | Number of cluster instances on the hull |
| Distribution Seed | $DS$ | — | 0 | Seed for hull-surface sampling |
| Scale Factor | $SF$ | — | −1 | Fixed scale when $>0$; $-1$ enables random scaling |
| Scale Range | $[SR_{\min}, SR_{\max}]$ | — | [0.1, 3.0] | Uniform random scale range for $SF=-1$ |
| Scale Seed | $SS$ | — | 0 | Seed for random scaling |

---

## 4 Scale Adaptation and Canopy Characterization

The tree produced by the first two stages has abstract parametric dimensions. This stage adapts it to the design height and crown spread, builds a simplified canopy envelope, and exposes it to radiation and flow modules.

### 4.1 Non-Uniform Scaling and Placement

Let the original bounding box of the complete tree mesh be $W_{\text{orig}} \times D_{\text{orig}} \times H_{\text{orig}}$, the target height $H_t$ and crown radius $R_c$. The non-uniform scaling is

$$\mathbf{T}_{\text{scale}} = \mathbf{S}\!\left(\mathbf{c}_{\text{bbox}},\; \frac{2R_c}{W_{\text{orig}}},\; \frac{2R_c}{D_{\text{orig}}},\; \frac{H_t}{H_{\text{orig}}}\right)$$

i.e. the two horizontal directions are normalized to the target crown diameter and the vertical to the target height. A translation then aligns the bottom centre of the tree with the planting point $\mathbf{P}$:

$$\mathbf{T}_{\text{move}} = \mathbf{T}_{\text{translate}}(\mathbf{P} - \mathbf{b}_{\text{center}})$$

Non-uniform scaling distorts the aspect ratio of individual clusters, but at building and urban scales tree height and crown spread are the quantities actually controlled in design; the treatment keeps external geometry strictly consistent with design parameters.

### 4.2 Simplified Canopy Envelope

The detail mesh contains many leaf facets and cannot be used directly for volume, projection and transmission path length. A closed simplified canopy envelope is therefore generated from the scaled detail model:

- **ShrinkWrap (default)**: `Mesh.ShrinkWrap` wraps the complex geometry into a nearly closed envelope mesh; the target edge length $L$ (Edge Length, default 1.0 m) controls its resolution;
- **Convex-hull fallback**: if ShrinkWrap is unavailable or fails, all mesh vertices are collected and a 3D convex hull (same algorithm family as Section 3.2) forms the envelope.

The simplified canopy is closed, single-layered and low-polygon; all volume and projection computations are performed on it.

### 4.3 Volume and Projection Area

- **Canopy volume**: from the mass properties of the closed envelope mesh:
$$V_{\text{crown}} = \text{Volume}(\text{Canopy})$$
- **Projection area**: to avoid overestimation from overlapping leaf facets, the projection is also derived from the simplified canopy:
  1. set all envelope vertices to $Z = 0$, projecting onto the XY plane;
  2. extract the outline of the planar projection;
  3. build a planar Brep from the closed outline (outer and inner loops handled automatically);
  4. compute the area:
$$A_{\text{proj}} = \text{Area}(\text{Brep}_{\text{proj}})$$

The planar region bounded by the projected outline is also exported as a 2D projection mesh, directly usable as a horizontal shading occluder in the radiation model or as the geometric basis for vegetation-resistance source terms in CFD preprocessing.

### 4.4 Leaf Area, Leaf Area Index and Leaf Area Density

- **Total leaf area**: sum of all facet areas of the scaled complete tree mesh (branches + clusters):
$$LA = \sum_{i} \text{Area}(\text{mesh}_i)$$
- **Leaf area index**: leaf area per unit ground projection area:
$$LAI = \frac{LA}{A_{\text{proj}}}$$
- **Leaf area density**: leaf area per unit canopy volume:
$$LAD = \frac{LA}{V_{\text{crown}}}$$

When a denominator is non-positive (degenerate envelope) the corresponding ratio is set to 0. With the defaults ($N_c = 500$ clusters on the canopy envelope), $LA$ scales nearly linearly with $N_c$, and $LAI$ and $LAD$ increase monotonically with $N_c$, allowing the required cluster count to be inferred from a target LAI.

### 4.5 Coupling with Radiation/Thermal Models

The output descriptors are used in downstream physical models as follows:

| Descriptor | Use |
|:---|:---|
| Detail tree mesh (Tree Detail) | Tree occlusion in decomposed view factors ($F_{\text{TVF}}$) and hit test for direct Beer-Lambert transmission in the radiation model |
| Simplified canopy mesh (Tree Canopy) | Path length $s$ for direct transmission and the diffuse characteristic canopy thickness $l$ (vertical extent of the joint bounding box of all canopy meshes) |
| $LAD$ | Together with extinction coefficient $k_c$, determines canopy transmittance $\tau = \exp(-k_c\cdot LAD\cdot s)$ |
| Projection mesh / projection area | Horizontal shading occlusion, shade-coverage analysis, and geometry of CFD vegetation-resistance zones |

The combination of $LAD$ and $k_c$ embodies the Beer-Lambert law: optical depth equals leaf area per unit volume ($LAD$) times travel distance ($s$) times the extinction coefficient ($k_c$, default 0.5). The accuracy of $V_{\text{crown}}$ and $LA$ estimated at this stage therefore directly determines foliage attenuation in downstream radiation calculations.

---

## 5 Program Implementation

### 5.1 Pipeline Flow

```
Branch skeleton generation (S, H, R, D, B, DG, LG, TR, RD, PS, Sd)
    ├── skeleton mesh TM, branch lines BL
    └── leaf-cluster distribution (LM, TM, BL, N_c, DS, SF, SR, SS)
            └── complete tree model (with foliage)
                    └── scale adaptation & canopy characterization (TM, P, H_t, R_c, L, ShrinkWrap)
                            ├── detail tree model (Tree Detail)
                            ├── simplified canopy (Tree Canopy) → V_crown
                            ├── projection mesh → A_proj
                            └── LA → LAI = LA/A_proj, LAD = LA/V_crown
```

Geometry flows one way through the three stages without feedback, so a parameter change in one stage affects only downstream results. All randomness comes from explicit seeds (skeleton, scatter positions, scatter scales), making repeated runs with the same parameters identical.

### 5.2 Numerical Robustness

- Skeleton generation validates physical parameters up front: $H>0$, $D\geq 0$, $B\geq 1$, $TR>0$, $RD\in(0,1]$, $PS\geq 3$; violations raise a runtime error and abort;
- Short parameter lists are padded automatically ($DG$ with 0.5, $LG$ with 1.0) and each entry is clamped to its valid range;
- Radius floor 0.001 m and length-factor floor 0.01 prevent degenerate pipes;
- $LAI$ and $LAD$ are set to 0 when the denominator is non-positive;
- Leaf meshes are optional: without them only the branch model is output and downstream pipeline stages still run.

### 5.3 Coordinate and Unit Conventions

A right-handed system is used (X east, Y north, Z up) with lengths in metres and internal angles in radians. Random processes use the system random-number generator under seed control; values are not guaranteed bit-identical across runtime versions, but are reproducible within a single run.

---

## 6 Parameter Summary

### 6.1 Skeleton Generation Parameters

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Trunk Start | $S$ | m | (0,0,0) | Trunk start / root |
| Trunk Height | $H$ | m | 3.0 | Trunk height |
| Branch Spread | $R$ | — | 0.6 | Tangent of branch angle and child-length factor |
| Recursion Depth | $D$ | — | 3 | Maximum recursion depth |
| Max Branches | $B$ | — | 5 | Maximum children per node |
| Division Graph | $DG_d$ | — | 0.5 (per level) | Level-wise branching probability |
| Length Graph | $LG_d$ | — | 1.0 (per level) | Level-wise length multiplier |
| Trunk Radius | $TR$ | m | 0.1 | Trunk radius |
| Radius Decay | $RD$ | — | 0.7 | Level-wise radius decay |
| Pipe Segments | $PS$ | — | 6 | Cylinder circumference segments |
| Seed | $Sd$ | — | 0 | Random seed |

### 6.2 Leaf-Cluster Distribution Parameters

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Cluster Count | $N_c$ | — | 500 | Number of cluster instances |
| Distribution Seed | $DS$ | — | 0 | Seed for scatter positions |
| Scale Factor | $SF$ | — | −1 | Fixed scale; −1 = random scaling |
| Scale Range | $[SR_{\min}, SR_{\max}]$ | — | [0.1, 3.0] | Random scale interval |
| Scale Seed | $SS$ | — | 0 | Seed for random scaling |

### 6.3 Scale Adaptation and Characterization Parameters

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Plant Point | $\mathbf{P}$ | m | (0,0,0) | Planting point |
| Height | $H_t$ | m | 7.0 | Target tree height |
| Crown Radius | $R_c$ | m | 3.0 | Target crown radius |
| Edge Length | $L$ | m | 1.0 | ShrinkWrap target edge length controlling canopy resolution |
| ShrinkWrap | — | — | true | true: ShrinkWrap; false: convex hull for the simplified canopy |

---

## 7 References

1. **Barber, C. B., Dobkin, D. P., & Huhdanpaa, H.** (1996). The Quickhull algorithm for convex hulls. *ACM Transactions on Mathematical Software*, 22(4), 469–483.
2. **Campbell, G. S., & Norman, J. M.** (1998). *An Introduction to Environmental Biophysics* (2nd ed.). Springer.
3. **de Reffye, P., Edelin, C., Françon, J., Jaeger, M., & Puech, C.** (1988). Plant models faithful to botanical structure and development. *ACM SIGGRAPH Computer Graphics*, 22(4), 151–158.
4. **Monteith, J. L., & Unsworth, M. H.** (2013). *Principles of Environmental Physics: Plants, Animals, and the Atmosphere* (4th ed.). Academic Press.
5. **Prusinkiewicz, P., & Lindenmayer, A.** (1990). *The Algorithmic Beauty of Plants*. Springer-Verlag.
6. **Ross, J.** (1981). *The Radiation Regime and Architecture of Plant Stands*. Dr. W. Junk Publishers.
7. **Weber, J., & Penn, J.** (1995). Creation and rendering of realistic trees. *Proceedings of SIGGRAPH '95*, 119–128.
