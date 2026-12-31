# Pedestrian Dynamics Module (NeosExplorer)

> NeosEnviSim v1.9.7.7 · Model documentation · This document reflects the current code base only
> Core implementation: `Components/Explorer/PedestrianSimulator.cs`, `ExplorerSimulator.cs`, `HybridSimulator.cs` and the configuration/visualization components

---

## 1 Overview

This module is an agent-based microscopic pedestrian simulation engine for buildings and urban public spaces. It advances a large population of heterogeneous pedestrians (agents) in a two-dimensional plane with discrete time steps. Each agent carries mass, body radius, desired speed, maximum speed, repulsion strength and visual range; its motion is governed by the **Social Force Model** (SFM), while higher-level navigation determines the desired-speed direction.

The module addresses three behavioural modes, each with its own navigation mechanism:

| Behavioural mode | Navigation mechanism | Main sources |
|:---|:---|:---|
| Path Following | Global static path (visibility graph + A\*) followed waypoint by waypoint | Helbing & Molnár (1995); Lozano-Pérez & Wesley (1979); Hart et al. (1968) |
| Exploring | Local real-time navigation with a visual-cone guide point and inertia | This module |
| Hybrid | The two mechanisms allocated randomly by a ratio | — |

The underlying dynamics (social force, obstacle repulsion, damping, integration update) are identical in all three modes; only the generation of the desired-speed direction $\mathbf{e}_i$ differs. The data layer consists of lightweight configuration objects: the agent generator defines individual attributes, the destination and interest points define the target sequence and dwelling behaviour, obstacles define geometric boundaries and repulsion parameters, and simulation settings define the time step, scheduling and global thresholds.

---

## 2 Social Force Dynamics

### 2.1 Equations of Motion

The velocity and position of each agent $i$ obey Newton's second law:

$$m_i \frac{d\mathbf{v}_i}{dt} = \mathbf{f}_i^{\text{drive}} + \mathbf{f}_i^{\text{obs}} + \mathbf{f}_i^{\text{soc}} + \mathbf{f}_i^{\text{damp}}$$

An explicit Euler scheme is used (semi-implicit update: velocity first, then position with the new velocity):

$$\mathbf{v}_i(t+\Delta t) = \mathrm{clip}_{v_i^{\max}}\!\left(\mathbf{v}_i(t) + \frac{\mathbf{F}_i}{m_i}\Delta t\right)$$

$$\mathbf{x}_i(t+\Delta t) = \mathbf{x}_i(t) + \mathbf{v}_i(t+\Delta t)\,\Delta t$$

where $\mathrm{clip}_{v^{\max}}$ denotes radial clipping to the speed limit $v_i^{\max}$. The movement direction $\mathbf{d}_i^{\text{move}}$ is the normalized actual displacement; if there is no displacement in the step but the velocity is non-zero, the velocity direction is used.

| Symbol | Meaning | Unit |
|:---:|:---|:---:|
| $m_i$ | Agent mass | kg |
| $\mathbf{v}_i$ | Current velocity vector | m/s |
| $\mathbf{x}_i$ | Current position vector | m |
| $\mathbf{F}_i$ | Net force on the agent | N |
| $\Delta t$ | Simulation time step | s |

### 2.2 Driving Force

The driving force relaxes the velocity toward the desired velocity $\mathbf{v}_i^{\text{des}}$ with a characteristic relaxation time $\tau_i$:

$$\mathbf{f}_i^{\text{drive}} = \frac{m_i}{\tau_i}\left(\mathbf{v}_i^{\text{des}} - \mathbf{v}_i\right) p_i$$

$$\mathbf{v}_i^{\text{des}} = \mathbf{e}_i \, v_i^{\text{des}} \, p_i$$

where $p_i$ is the strength factor (Section 6.2). The desired-speed direction $\mathbf{e}_i$ depends on the navigation state: in normal navigation it points to the current target $\mathbf{x}_{\text{target}}$ (current waypoint, interest point or destination):

$$\mathbf{e}_i = \frac{\mathbf{x}_{\text{target}} - \mathbf{x}_i}{\left\|\mathbf{x}_{\text{target}} - \mathbf{x}_i\right\|}$$

In the inertia state $\mathbf{e}_i = \mathbf{d}_i^{\text{move}}$; in exploring mode with inertia and an active guide point, the desired velocity blends the inertia and guide directions (Section 4.2). Note that $p_i$ scales both the desired velocity and the driving-force gain, so the strength factor affects the effective driving stiffness through $p_i^2$.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Desired speed | $v_i^{\text{des}}$ | m/s | 1.3 | Unconstrained walking speed; typical [0.5, 2.0] |
| Maximum speed | $v_i^{\max}$ | m/s | 2.5 | Speed limit; up to 5 for running |
| Relaxation time | $\tau_i$ | s | 0.5 | Acceleration/deceleration time constant |
| Strength factor | $p_i$ | — | 1.0 | Attractiveness scaling of the current leg (interest point or destination) |

### 2.3 Obstacle Repulsion Force

Obstacle boundaries exert a short-range exponential repulsion:

$$\mathbf{f}_i^{\text{obs}} = \sum_j A_j \exp\!\left(-\frac{d_{ij}^{\text{eff}}}{B_j}\right)\mathbf{n}_{ij}$$

$$d_{ij}^{\text{eff}} = \max\!\left(d_{ij} - r_i,\; 0.001\right)$$

where $d_{ij}$ is the distance from the agent centre to the closest point on the obstacle curve, $r_i$ the body radius and $\mathbf{n}_{ij}$ the unit vector from that closest point to the agent centre. When the agent overlaps the obstacle ($d_{ij} \leq r_i$), the effective distance is 0.001 m, so the repulsion reaches $A_j e^{-0.001/B_j} \approx A_j$ and prevents further penetration. Obstacle curves must be closed polylines drawn counter-clockwise so that the normal and interior conventions are consistent.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Obstacle repulsion strength | $A_j$ | N | 500 | Repulsion magnitude near contact |
| Obstacle effect distance | $B_j$ | m | 0.2 | Decay length, controlling the thickness of the "perceived boundary" |
| Body radius | $r_i$ | m | 0.3 | Equivalent cylinder radius of the agent |

### 2.4 Pedestrian Interaction Force

Agent–agent interaction uses a piecewise exponential form with three regimes according to overlap and distance; the interaction range is $10\,\tilde{d}_{ij}$ (with $\tilde{d}_{ij} = r_i + r_j$ the sum of the two radii), beyond which the weak repulsion is negligible:

**① Body overlap ($d_{ij} < \tilde{d}_{ij}$, $d_{\text{eff}} < 0$)** — elastic-compression strong repulsion:

$$\mathbf{f}_{ij}^{\text{strong}} = \frac{A_i + A_j}{2}\exp\!\left(\frac{-d_{\text{eff}}}{l_o}\right)\mathbf{n}_{ij}, \qquad l_o = 0.1\ \text{m}$$

where $d_{\text{eff}} = d_{ij} - \tilde{d}_{ij}$ and the overlap is $-d_{\text{eff}} = \tilde{d}_{ij} - d_{ij}$. The characteristic length $l_o = 0.1$ m represents the short-range restitution scale of body compression.

**② Close range ($\tilde{d}_{ij} \leq d_{ij} < 2\tilde{d}_{ij}$)** — medium repulsion:

$$\mathbf{f}_{ij}^{\text{med}} = \frac{A_i + A_j}{2}\exp\!\left(-\frac{d_{ij}}{\tilde{d}_{ij}}\right)\mathbf{n}_{ij}$$

**③ Social distance ($2\tilde{d}_{ij} \leq d_{ij} < 10\tilde{d}_{ij}$)** — weak repulsion:

$$\mathbf{f}_{ij}^{\text{weak}} = A_i \exp\!\left(-\frac{d_{ij}}{2\tilde{d}_{ij}}\right)\mathbf{n}_{ij}$$

The direction $\mathbf{n}_{ij}$ points from agent $j$ to agent $i$. The three branches are continuous in magnitude at the regime boundaries but not continuously differentiable (at $d_{ij}=\tilde{d}_{ij}$ branches ② and ③ give $\frac{A_i+A_j}{2}e^{-1}$ and $A_i e^{-0.5}$ respectively); this is a piecewise empirical construction.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Agent repulsion strength | $A_i$ | N | 3.0 | Individual social repulsion magnitude |
| Inter-agent distance | $d_{ij}$ | m | — | Euclidean distance between centres |
| Sum of radii | $\tilde{d}_{ij}$ | m | 0.6 | $r_i + r_j$ |
| Overlap characteristic length | $l_o$ | m | 0.1 | Repulsion decay scale under body overlap |

### 2.5 Damping and Speed Limit

Damping represents environmental friction and energy dissipation, making velocity decay exponentially without driving:

$$\mathbf{f}_i^{\text{damp}} = -\mu\,\mathbf{v}_i$$

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Damping coefficient | $\mu$ | kg/s | 0.5 | Velocity dissipation coefficient |

The maximum-speed constraint is imposed after the velocity update:

$$\left\|\mathbf{v}_i(t+\Delta t)\right\| = \min\!\left(\left\|\mathbf{v}_i(t+\Delta t)\right\|,\; v_i^{\max}\right)$$

### 2.6 Time Discretization and Stepping

The simulation advances in discrete time steps, each representing $\Delta t$ (Time Per Step) of physical time, with a fixed number of steps per solution iteration. With all forces evaluated at the same instant (explicit scheme), the step should be much smaller than the minimum of $\tau_i$ and the damping time $m_i/\mu$. The defaults $\Delta t = 0.1$ s and $\tau_i = 0.5$ s satisfy $\Delta t < \tau_i$.

---

## 3 Global Path Planning (Visibility Graph + A\*)

In path-following mode a global shortest path from the start through the interest points to the destination is computed offline for each agent (or spawn point), and followed waypoint by waypoint.

### 3.1 Obstacle Offset and Visibility Graph

1. **Navigation offset**: each obstacle curve is offset outward by $\delta_{\text{nav}}$ to form a safety boundary; on failure the original curve is used;
2. **Vertex set**: the start, interest points, destination and the vertices of the offset curves are collected;
3. **Visible edges**: for every vertex pair $(u,v)$ the segment is tested for **internal intersection** with any offset curve; visible pairs become undirected edges weighted by Euclidean distance;
4. **A\* search**: with the Euclidean heuristic

$$h(\mathbf{x}) = \left\|\mathbf{x} - \mathbf{x}_{\text{goal}}\right\|$$

the shortest path is found in the graph and converted into a polyline.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Navigation offset | $\delta_{\text{nav}}$ | m | 0.5 | Outward safety margin of obstacles |

### 3.2 Visibility Test

Edge validity is confirmed by two complementary checks:

- **Curve intersection test**: Rhino `Intersection.CurveCurve` is used; the edge is rejected only if an internal intersection exists (endpoint touching is ignored with a vertex tolerance of 0.1);
- **Interior sample test**: the segment is sampled at $1/4$, $1/2$ and $3/4$; if any sample lies inside an offset obstacle curve the edge is rejected.

### 3.3 Target Sequence and Visit Order

With multiple interest points the path is solved leg by leg and concatenated (duplicate junction points removed). The target sequence depends on the interest-point visit mode:

**Automatic mode (default)**: interest points are sorted in ascending straight-line distance from the start:

$$\mathcal{W} = \left[\mathbf{x}_{\text{start}},\; \operatorname{sort}\left(\mathcal{P}_{\text{POI}},\; \|\cdot - \mathbf{x}_{\text{start}}\|\right),\; \mathbf{x}_{\text{end}}\right]$$

**Index-order mode**: interest points are visited strictly in the order of the input list:

$$\mathcal{W} = \left[\mathbf{x}_{\text{start}},\; \mathbf{x}_{\text{POI}}^{(0)},\; \mathbf{x}_{\text{POI}}^{(1)},\; \dots,\; \mathbf{x}_{\text{end}}\right]$$

In index-order mode the return-trip order can also be controlled: returning agents either keep the forward order or reverse it (visiting the last-visited interest point first).

### 3.4 Path Following

An agent starts at waypoint 0 with the current index set to 1. Every time step, the distance to the current waypoint is checked: if it is below the guide threshold $\delta_{\text{guide}}$, the index advances to the next waypoint and an inertia counter $T_{\text{inertia}}$ (steps) is activated. During inertia the desired direction is the actual movement direction (not the waypoint direction), giving a smooth turn at corners instead of an instantaneous change of heading; when the counter reaches zero the agent resumes steering toward the new waypoint.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Guide threshold | $\delta_{\text{guide}}$ | m | 1.0 | Distance at which a waypoint counts as reached |
| Inertia duration | $T_{\text{inertia}}$ | steps | 15 | Steps of direction persistence after reaching a waypoint |

---

## 4 Exploring Behaviour Model

Exploring mode requires no precomputed path: agents decide their direction in real time from local visual information and inertia, mimicking pedestrians who wander without a fixed route.

### 4.1 Guide-Point Detection

When the straight path from the agent to the current target (interest point or destination) is blocked by an obstacle, or the agent is stuck, the nearest vertex of the offset obstacle curves inside the visual cone is searched as the guide point $\mathbf{x}_{\text{guide}}$. A candidate vertex must satisfy:

$$\arccos\!\left(\mathbf{d}_i^{\text{move}} \cdot \frac{\mathbf{x}_v - \mathbf{x}_i}{\|\mathbf{x}_v - \mathbf{x}_i\|}\right) \leq \frac{\alpha_i}{2}$$

$$0.5\,r_i \leq \left\|\mathbf{x}_v - \mathbf{x}_i\right\| \leq D_i^{\text{view}}$$

i.e. the vertex lies ahead of the movement direction within the visual half-angle $\alpha_i/2$ and visual distance $D_i^{\text{view}}$, yet not closer than $0.5 r_i$ (preventing a guide point at the agent's own position). The nearest qualifying vertex is selected.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Field-of-view angle | $\alpha_i$ | rad | $\pi$ | Total cone angle (default 180°) |
| Visual distance | $D_i^{\text{view}}$ | m | 20.0 | Maximum visible distance |
| Guide threshold | $\delta_{\text{guide}}$ | m | 1.0 | Distance at which a guide point triggers inertia |

### 4.2 Inertia Mechanism and Velocity Blending

When the distance to the guide point falls below $\delta_{\text{guide}}$, the guide point is released and inertia is activated (counter set to $T_{\text{inertia}}$). During inertia the desired velocity blends the inertia and guide directions:

$$\mathbf{v}^{\text{des}} = 0.6\,\mathbf{v}^{\text{inertia}} + 0.4\,\mathbf{v}^{\text{guide}}$$

$$\mathbf{v}^{\text{inertia}} = \mathbf{d}_i^{\text{move}}\,v_i^{\text{des}}\,p_i, \qquad \mathbf{v}^{\text{guide}} = \frac{\mathbf{x}_{\text{guide}} - \mathbf{x}_i}{\|\mathbf{x}_{\text{guide}} - \mathbf{x}_i\|}\,v_i^{\text{des}}\,p_i$$

The 0.6/0.4 weights express an "inertia-first, guidance-corrected" local navigation strategy that prevents oscillation between adjacent guide points. When at most 5 inertia steps remain, the guide point is unloaded early and only the inertia term remains, giving a smooth end to the obstacle-avoidance manoeuvre; at zero the inertia state is cleared and direct steering toward the target resumes.

### 4.3 Obstacle Detection

In exploring mode an avoidance manoeuvre is triggered when the segment from the agent position to the current target has an internal intersection with any obstacle offset curve offset by $r_i$:

$$\text{blocked} = \mathrm{InternalIntersection}\!\left(\overline{\mathbf{x}_i \mathbf{x}_{\text{target}}},\; \mathrm{Offset}(\text{Obstacle}, r_i)\right) \neq \varnothing$$

If blocked, the guide-point search is performed and the agent steers toward the guide point; if the path is clear no guide point is used and the agent moves straight to the target. Note that exploring mode uses the agent radius $r_i$ for collision detection and the navigation offset $\delta_{\text{nav}}$ for guide-point candidates.

### 4.4 Stuck Detection and Recovery

**Detection**: the displacement within $T_{\text{stay}} + 10$ time steps falls below $\epsilon_{\text{stuck}}$:

$$\left\|\mathbf{x}_i(t) - \mathbf{x}_i(t - T_{\text{stay}} - 10)\right\| < \epsilon_{\text{stuck}}$$

with $\epsilon_{\text{stuck}} = 0.1$ m in path-following mode and $\epsilon_{\text{stuck}} = 0.5\,r_i$ in exploring mode.

**Recovery**:

- **Exploring mode**: once flagged as stuck, the guide-point search is repeated until sufficient displacement is detected, then the flag clears automatically;
- **Path-following mode**: the nearest visible waypoint within view is selected as recovery target $\mathbf{x}_{\text{rec}}$ and the agent is driven toward it with the destination strength; on arrival normal path following resumes; if $N_{\text{recover}}$ steps elapse without arrival, the stuck flag is forcibly cleared and the original path following restored.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Recovery step limit | $N_{\text{recover}}$ | steps | 25 | Maximum recovery attempts in path-following mode |

---

## 5 Hybrid Mode

Hybrid mode allocates the two navigation mechanisms proportionally within one population. At generation each agent draws a uniform random number $\xi_i \sim U(0,1)$ and is classified by the wander ratio $W_R$:

$$\text{mode}_i = \begin{cases} \text{Exploring}, & \xi_i < W_R \\ \text{PathFollowing}, & \xi_i \geq W_R \end{cases}$$

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Wander ratio | $W_R$ | — | 0.0 | $W_R=0$: all path-following; $W_R=1$: all exploring |

Exploring and path-following agents share the same social force field and repel one another, so the hybrid mode can be used to study interference between purposeful pedestrian streams and wandering pedestrians.

---

## 6 Interest Points, Dwelling Behaviour and Destination

### 6.1 Arrival, Dwelling and Departure

Interest points are optional intermediate targets visited in the order of the path legs. When the distance to an interest point falls below $r_{\text{interest}}$, the agent enters the dwelling state, which is a **stochastic waiting process**:

1. The dwell counter $c_i$ starts at 0 and increases every time step; meanwhile the velocity is zero, the position is frozen and the motion update is skipped;
2. Each step the agent leaves independently with probability $p_{\text{leave}}$;
3. If $c_i \geq T_{\text{stay}}$ the agent leaves forcibly.

The dwell duration $T$ therefore follows a truncated geometric distribution:

$$P(T = k) = (1 - p_{\text{leave}})^{k} p_{\text{leave}}, \quad k = 0, \dots, T_{\text{stay}}-1; \qquad P(T = T_{\text{stay}}) = (1 - p_{\text{leave}})^{T_{\text{stay}}}$$

with expected dwell $\mathbb{E}[T] = \sum_{k=0}^{T_{\text{stay}}-1} (1-p_{\text{leave}})^k = \frac{1-(1-p_{\text{leave}})^{T_{\text{stay}}}}{p_{\text{leave}}}$. After leaving, the agent is flagged as "just left the interest point" and advances to the next interest point (or destination), preventing immediate re-triggering of arrival at the same point.

Agents reaching the destination (distance below $r_{\text{dest}}$) are removed from the simulation.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Interest strength | $s_{\text{interest}}$ | — | 1.0 | Strength factor while heading to an interest point |
| Interest radius | $r_{\text{interest}}$ | m | 1.0 | Arrival threshold at an interest point |
| Stay duration | $T_{\text{stay}}$ | steps | 5 | Maximum dwell steps |
| Leave probability | $p_{\text{leave}}$ | — | 0.05 | Independent per-step departure probability |
| Destination strength | $s_{\text{dest}}$ | — | 1.0 | Strength factor while heading to the destination |
| Destination radius | $r_{\text{dest}}$ | m | 1.0 | Arrival threshold at the destination |

### 6.2 Strength Factor

The strength factor is determined by the current leg: $s_{\text{interest}}$ while unvisited interest points remain, otherwise $s_{\text{dest}}$. Since it scales both the desired velocity and the driving-force gain, it can express different attractiveness of different legs (e.g. a shopping street versus an ordinary corridor).

### 6.3 Return Trips

The destination setting can create a returning agent alongside each forward agent. The return path is the reverse of the forward path: it starts at the forward destination, ends at the original start, and the interest-point sequence is reversed or preserved according to Section 3.3.

---

## 7 Agent Generation and Scheduling

Each spawn point defines a "template agent"; during simulation new agents are emitted at that point every spawn interval $\Delta t_{\text{spawn}}$ (steps):

$$\Delta t_{\text{spawn}} : \quad \text{one agent every } \Delta t_{\text{spawn}} \text{ steps}, \quad t_{\text{spawn}}^{(0)} = \mathrm{rand}(0, \Delta t_{\text{spawn}})$$

The first release is randomized uniformly in $[0, \Delta t_{\text{spawn}}]$ so that several spawn points do not release agents in synchrony (which would be unrealistic). The concurrent population is limited by $N_{\max}$. New agents inherit all physical and perceptual parameters of the template, start with zero velocity and zero movement direction, and are bound to the precomputed path of their spawn point.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Mass | $m$ | kg | 65.0 | Pedestrian mass |
| Desired speed | $v^{\text{des}}$ | m/s | 1.3 | Desired walking speed |
| Maximum speed | $v^{\max}$ | m/s | 2.5 | Speed limit |
| Body radius | $r$ | m | 0.3 | Equivalent cylinder radius |
| Repulsion strength | $A$ | N | 3.0 | Inter-agent social repulsion magnitude |
| Field-of-view angle | $\alpha$ | rad | $\pi$ | Total cone angle |
| Visual distance | $D^{\text{view}}$ | m | 20.0 | Maximum visible distance |
| Spawn interval | $\Delta t_{\text{spawn}}$ | steps | 50 | Release interval of one spawn point |
| Relaxation time | $\tau$ | s | 0.5 | Driving-force response time constant |
| Maximum agents | $N_{\max}$ | — | 20 | Concurrent population limit |

---

## 8 Evacuation Analysis

When a closed evacuation-area curve is supplied, each time step counts the remaining agents inside $N_{\text{remain}}(t)$ and compares it with the initial number $N_{\text{initial}}$. Evacuation is complete when

$$N_{\text{remain}}(t) \leq N_{\text{target}} = \left\lceil N_{\text{initial}}\,(1 - \eta_{\text{evac}}) \right\rceil$$

and the evacuation time is recorded as

$$t_{\text{evac}} = n_{\text{step}} \cdot \Delta t$$

where $n_{\text{step}}$ is the cumulative number of steps at that instant and $\eta_{\text{evac}}$ the completion ratio (default 0.95). Inside/outside tests use a geometric tolerance of 0.1. Evacuation time enables comparison of layouts, exit widths and obstacle arrangements.

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Evacuation completion ratio | $\eta_{\text{evac}}$ | — | 0.95 | Fraction evacuated required for completion |
| Evacuation time | $t_{\text{evac}}$ | s | — | Time to reach the completion ratio |

---

## 9 Program Implementation

### 9.1 Module Structure

Four object categories cooperate:

- **Data objects**: `Agent` (individual state and behavioural parameters), `Obstacle` (curve and repulsion parameters, providing `GetForce`), and the planned path polyline;
- **Configuration components**: agent generator, destination, interest point, obstacle, and simulation settings collect and validate parameters and encapsulate them as objects;
- **Simulators**: path-following, exploring and hybrid simulators implement the corresponding navigation logic while sharing the same mechanical update pipeline;
- **Post-processing**: agent deconstruction (position, velocity, trajectory, view cone, state, etc.) and crowd-density grid visualization.

### 9.2 Coordinate Projection and Planar Assumption

All computations are performed in the XY plane: agent positions, obstacle curves, path points and interest points are projected to $Z=0$ before use, and velocity and force vectors update only the X and Y components. This simplification matches the two-dimensional character of pedestrian motion at the building-plan scale.

### 9.3 Order of Operations within a Time Step

1. **Spawn scheduling**: check each spawn-point timer and emit a new agent when the interval has elapsed and $N_{\max}$ is not exceeded;
2. **Obstacle offset curves** (cached on demand): generate the offset curve of every obstacle with the navigation offset;
3. **Per-agent state handling**: update movement direction; if dwelling at an interest point, perform the departure test and possibly skip the remaining motion; test arrival at interest points and destination;
4. **Navigation target and desired velocity**: path-following mode takes the current waypoint (or movement direction in inertia); exploring mode searches a guide point when the path is blocked or the agent is stuck and builds the blended inertia/guide velocity;
5. **Force computation**: driving force, obstacle repulsion, three-regime pedestrian interaction force, and damping are summed;
6. **Integration update**: explicit velocity and position update, speed clipping, trajectory append;
7. **Removal and cleanup**: remove agents reaching the destination and clear their path index, inertia counter and dwell counter; in path-following mode apply stuck recovery.

### 9.4 State Maintenance and Numerical Robustness

- Each simulator maintains per-agent inertia counters, dwell counters, path indices and guide-point state keyed by the agent's unique identifier;
- Normalization of directions is always preceded by a length test (0.001 m or 0.001 m/s) to avoid zero-vector division;
- Path visibility treats endpoint and internal intersections separately, and the sample-point test complements curve intersection (union of both as the rejection criterion);
- Obstacle closest-point queries use Rhino `Curve.ClosestPoint`; on failure the repulsion defaults to zero distance (maximum force) with a zero direction vector to avoid exceptions;
- Settings and template objects are reset on demand: triggering the reset switch clears the current agent table and all state dictionaries and re-initializes spawn timers and evacuation statistics.

### 9.5 Visualization and Output

The simulator outputs, per frame, the agent list, trajectory points, current step count, completion flag, total simulation time and evacuation time. Agent deconstruction can expose trajectory, force, velocity, movement direction, view cone and state text (MOVING/STAYING/LEAVING). Crowd-density visualization divides space into regular cells (default spacing 2 m), counts agents per cell and converts the count to a relative density percentage for heat-map display.

---

## 10 Parameter Summary

### 10.1 Simulation Settings

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Steps Per Iteration | $N_{\text{step}}$ | steps | 5 | Time steps advanced per solution iteration |
| Time Per Step | $\Delta t$ | s | 0.1 | Time step |
| Recovery Steps | $N_{\text{recover}}$ | steps | 25 | Stuck-recovery limit in path-following mode |
| Max Agents | $N_{\max}$ | — | 20 | Maximum concurrent agents |
| Max Iteration Steps | — | steps | 0 (unlimited) | Total step budget |
| Guide Threshold | $\delta_{\text{guide}}$ | m | 1.0 | Waypoint/guide-point arrival threshold |
| Inertia Duration | $T_{\text{inertia}}$ | steps | 15 | Inertia persistence |
| Damping Coefficient | $\mu$ | — | 0.5 | Velocity damping coefficient |
| Navigation Offset | $\delta_{\text{nav}}$ | m | 0.5 | Obstacle navigation offset |
| Evacuation Completion Ratio | $\eta_{\text{evac}}$ | — | 0.95 | Evacuation completion fraction |
| Wander Ratio | $W_R$ | — | 0.0 | Exploring fraction in hybrid mode |

### 10.2 Individual and Interaction Parameters

| Parameter | Symbol | Unit | Default |
|:---|:---:|:---:|:---:|
| Mass | $m$ | kg | 65.0 |
| Desired speed | $v^{\text{des}}$ | m/s | 1.3 |
| Maximum speed | $v^{\max}$ | m/s | 2.5 |
| Body radius | $r$ | m | 0.3 |
| Repulsion strength | $A$ | N | 3.0 |
| Field-of-view angle | $\alpha$ | rad | $\pi$ |
| Visual distance | $D^{\text{view}}$ | m | 20.0 |
| Spawn interval | $\Delta t_{\text{spawn}}$ | steps | 50 |
| Relaxation time | $\tau$ | s | 0.5 |
| Obstacle repulsion strength | $A_j$ | N | 500 |
| Obstacle effect distance | $B_j$ | m | 0.2 |

---

## 11 References

1. **Helbing, D., & Molnár, P.** (1995). Social force model for pedestrian dynamics. *Physical Review E*, 51(5), 4282–4286.
2. **Helbing, D., Farkas, I., & Vicsek, T.** (2000). Simulating dynamical features of escape panic. *Nature*, 407, 487–490.
3. **Hart, P. E., Nilsson, N. J., & Raphael, B.** (1968). A formal basis for the heuristic determination of minimum cost paths. *IEEE Transactions on Systems Science and Cybernetics*, 4(2), 100–107.
4. **Lozano-Pérez, T., & Wesley, M. A.** (1979). An algorithm for planning collision-free paths among polyhedral obstacles. *Communications of the ACM*, 22(10), 560–570.
5. **Moussaïd, M., Helbing, D., & Theraulaz, G.** (2011). How simple rules determine pedestrian behavior and crowd disasters. *Proceedings of the National Academy of Sciences*, 108(17), 6884–6888.
6. **Schadschneider, A., Chowdhury, S., & Nishinari, K.** (2010). *Stochastic Transport in Complex Systems: From Molecules to Vehicles*. Elsevier.
