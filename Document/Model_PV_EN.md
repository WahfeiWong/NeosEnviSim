# Photovoltaic (PV) Radiation and Energy-Yield Model

> NeosEnviSim v1.9.7.7 · Model documentation · This document reflects the current code base only
> Core implementation: `Core/Rad&PVcore/`, `Core/ThermalComfortCore/HumanExposureModel.cs`, `Core/CommonCore/SolarGeometry.cs`, `Components/Energy/NeosRadSim.cs` and settings components

---

## 1 Overview

This module forms a complete simulation chain from weather forcing to AC-side energy output. Driven by hourly EPW weather data and a three-dimensional building/vegetation environment, it sequentially solves solar position, occlusion and view factors, irradiance on tilted surfaces, rear-side irradiance of bifacial modules, cell temperature, temperature-corrected efficiency, DC power, and — through the inverter and MPPT model — AC power.

The physical basis and literature source of each sub-model are:

| Sub-model | Physical content | Reference |
|:---|:---|:---|
| Solar position | Solar zenith / azimuth | Reda & Andreas (2004), NREL-SPA |
| Incidence-angle modifier | Angle-dependent glass reflection | ASHRAE Handbook |
| Occlusion & view factors | Reverse ray tracing, decomposed view factors | This module |
| Direct transmission | Beer-Lambert canopy attenuation, translucent transmittance | Ross (1981); Campbell & Norman (1998) |
| Sky diffuse | Isotropic / Perez anisotropic | Liu & Jordan (1963); Perez et al. (1987, 1990) |
| Bifacial gain | View factors + regular-array row-shading correction | Marion et al. (2017) |
| Cell temperature | Faiman and NOCT heat-balance models | Faiman (2008); IEC 61215-1 |
| Efficiency correction | Linear power temperature coefficient | IEC 60891 |
| Inverter / MPPT | PVWatts part-load efficiency curve and string-voltage window | Dobos (2012); King et al. (2004) |

A **gross-area convention** applies throughout: the face area $A$ is the module gross area (including frame and gaps) and the efficiency $\eta$ is referenced to the gross area, so DC power is obtained directly from irradiance and gross area without applying an active-area ratio a second time. The bifacial gain is likewise referenced to the gross area.

---

## 2 Solar Position and Geometry

### 2.1 Solar Position (NREL-SPA)

The solar position at each time is obtained with the NREL Solar Position Algorithm (SPA). In EPW records Hour=1, Minute=60 denotes the interval 00:00–01:00; the model evaluates the **midpoint** of that hourly interval (full hour plus 30 min) to match the interval-average meaning of hourly irradiance. Inputs include year, month, day, hour, minute, second, time zone, latitude, longitude, elevation, atmospheric pressure, dry-bulb temperature, and the year-dependent atmospheric correction $\Delta T$ (`EstimateDeltaT`), with $\Delta U_1 = 0$. The outputs are the solar zenith angle $Z$ and the azimuth (astronomical convention: 0° = South, clockwise).

When $Z \geq 90.8334^{\circ}$ (the sunset threshold including atmospheric refraction) the hour is classified as night: all irradiance and energy terms are set to zero and the cell temperature equals the ambient temperature.

### 2.2 Sun Direction Vector

The astronomical azimuth is converted to the geographic azimuth $A = A_{\text{astro}} + 180^{\circ} \pmod{360^{\circ}}$ (0° = North, clockwise), and the unit vector pointing to the sun is constructed in the local frame (X = East, Y = North, Z = Up):

$$\vec{s} = \left(\sin A \sin Z,\; \cos A \sin Z,\; \cos Z\right)$$

### 2.3 Tilt and Incidence Angle

The unit surface normal $\vec{n}$ determines the surface tilt angle $\beta$ (0° = horizontal, 90° = vertical):

$$\beta = \arccos\left(\left|\vec{n} \cdot \hat{z}\right|\right)$$

The incidence angle $\theta$ follows from the sun–normal angle:

$$\cos\theta = \vec{n} \cdot \vec{s}, \qquad \theta = \arccos(\cos\theta) \in [0, \pi]$$

Only when $\cos\theta > 0$ does the face receive direct radiation on its front side.

### 2.4 Incidence-Angle Modifier (IAM)

Direct radiation suffers angle-dependent reflection loss at the glass cover, represented by the simplified ASHRAE expression:

$$\text{IAM}(\theta) = \max\!\left(0,\; \min\!\left(1,\; 1 - b_0\left(\frac{1}{\cos\theta} - 1\right)\right)\right)$$

When $\cos\theta \leq 0.01$, $\text{IAM} = 0$. The coefficient $b_0$ is typically 0.05 for standard PV glass and about 0.03 for anti-reflective coatings.

---

## 3 Occlusion and View Factors

### 3.1 Uniform Hemisphere Sampling

Sky-hemisphere sampling uses a Fibonacci spherical spiral that generates **exactly $N$** upper-hemisphere directions with equal-solid-angle weighting, i.e. $z$ uniform on $[0,1]$:

$$z_i = 1 - \frac{i + 0.5}{N}, \quad r_i = \sqrt{1 - z_i^2}, \quad \varphi_i = \varphi_g \, i$$

where $\varphi_g = \pi(3-\sqrt{5})$ is the golden angle (≈2.39996 rad). Compared with "sample the full sphere then filter $z>0$", this guarantees all samples lie in the upper hemisphere with no zenith bias; for the default $N=500$ it resolves view-factor variations of about 0.2%.

All faces share the same set of sky directions **fixed in the world coordinate system** (upper hemisphere). For each face only sky directions lying in its front hemisphere, $\vec{d}\cdot\vec{n} \geq 0.001$, are considered, but the normalization denominator is always the total number of sky-hemisphere samples $N$ (not the number of valid directions inside the local face hemisphere).

### 3.2 Decomposed View Factors

View factors follow the fixed sky-hemisphere definition: $F_{\text{SVF}}$ is the fraction of the **fixed sky hemisphere** visible from the face, with or without obstruction (including mutual shading within the array). Let $N$ be the total number of sky-hemisphere sample directions; the sky directions inside the face front hemisphere are partitioned into four mutually exclusive classes and every count is divided by $N$:

$$F_{\text{SVF}} = \frac{N_{\text{sky}}}{N}, \quad F_{\text{OVF,opaque}} = \frac{N_{\text{opaque}}}{N}, \quad F_{\text{TVF}} = \frac{N_{\text{tree}}}{N}, \quad F_{\text{TRVF}} = \frac{N_{\text{trans}}}{N}$$

| Symbol | Meaning | Obstacles |
|:---:|:---|:---|
| $F_{\text{SVF}}$ | Sky view factor; ray unobstructed | — |
| $F_{\text{OVF,opaque}}$ | Opaque obstacle view factor | Buildings, other PV modules (treated as opaque) |
| $F_{\text{TVF}}$ | Tree view factor | Tree detail meshes (TreeDetail) |
| $F_{\text{TRVF}}$ | Translucent view factor | Translucent shade meshes (TranslucentShade) |

The four components sum to the geometric share of the sky hemisphere lying inside the face front hemisphere, $F_{\text{geom}}^{\text{front}}$ (for upward-facing panels, $\theta=\arccos(n_z)$ is the angle between the normal and the zenith, numerically equal to the tilt $\beta$):

$$F_{\text{SVF}} + F_{\text{OVF,opaque}} + F_{\text{TVF}} + F_{\text{TRVF}} = F_{\text{geom}}^{\text{front}} = 1-\frac{\theta}{\pi}$$

With no obstruction, $F_{\text{SVF}} = 1-\beta/\pi$: 1 for a horizontal face ($\beta=0$), 0.5 for a vertical face ($\beta=\pi/2$), and less than 1 for any tilted face. The rear side is treated identically with $-\vec{n}$; its geometric share is $F_{\text{geom}}^{\text{rear}} = \theta/\pi$ and, unobstructed, $F_{\text{SVF,rear}} = \beta/\pi$: 0 for a horizontal face facing up, 0.5 for a vertical face, and front + rear sum to 1 when unobstructed. In the code $F_{\text{geom}}$ is taken as the fraction of the same sample set falling inside the face hemisphere, $N_{\text{valid}}/N$.

For irradiance weighting relative to the tilted-plane reference, the occlusion ratio normalized by the face-visible sky share is defined as

$$\kappa_i = \frac{F_i}{F_{\text{geom}}}, \quad i \in \{\text{SVF}, \text{OVF}, \text{TVF}, \text{TRVF}\}$$

Unobstructed faces give $\kappa_{\text{SVF}} = 1$ for any tilt; with obstruction $\kappa_{\text{SVF}}$ is the unobstructed fraction of the face-visible sky.

**Classification priority**: when a direction intersects several obstacle types, it is assigned in the order "opaque > tree detail > translucent shade", preventing canopy behind a building from being wrongly credited to the vegetation-transmission class. The simplified canopy mesh (TreeCanopy) serves only for the Beer-Lambert path length and the diffuse characteristic thickness; it does **not** take part in view-factor occlusion.

The ray origin is offset along the face normal by $d_{\text{off}}$ (default 0.01 m); intersection is accepted for $t \in (0.001,\, d_{\max}]$, with $d_{\max}$ the maximum trace distance (default 10000 m).

### 3.3 Direct Transmission Factor

Traditional shading is binary (visible / hidden). To represent **partial transmission** through vegetation and translucent materials, a ray is cast from each face toward the sun to compute the cumulative direct transmission factor $\tau_{\text{DNI}}$:

$$\tau_{\text{DNI}} = \tau_{\text{opaque}} \cdot \tau_{\text{tree}} \cdot \tau_{\text{trans}}$$

where:

- **Opaque obstacles**: any intersection with an opaque mesh gives $\tau_{\text{DNI}} = 0$ (full block, highest priority; nothing behind it is considered);
- **Tree canopy**: if the ray intersects any tree detail mesh, attenuation follows the Beer-Lambert law over the path length $s$ through the simplified canopy meshes:

$$\tau_{\text{tree}} = \exp\left(-k_c \cdot \text{LAD} \cdot s\right)$$

where $k_c$ is the extinction coefficient and LAD the leaf area density. The path length $s$ is the sum of chord lengths inside each canopy mesh:

$$s = \sum_{m} \left(t_{\max}^{(m)} - t_{\text{entry}}^{(m)}\right)$$

If the ray origin lies inside a canopy (odd number of intersections), $t_{\text{entry}} = 0$; each canopy mesh is accumulated separately so that air between separate crowns is not counted as canopy.

- **Translucent shades**: each intersection with a translucent mesh multiplies the transmittance by the material transmittance $\tau_{\text{mat}}$, i.e. $\tau_{\text{trans}} = \tau_{\text{mat}}^{\,n_{\text{hit}}}$.

**When several obstacle types lie along the ray, their transmissions multiply**, consistent with passing sequentially through several attenuating layers: e.g. a shade of transmittance 0.3 followed by canopy of transmittance 0.6 yields 0.18 in total.

**The PV array itself acts as an occluder**: all PV module meshes are merged into the opaque obstacle set for direct-beam calculation (consistent with view-factor calculation, where other modules are treated as opaque), so inter-row and inter-module mutual shading acts on both direct and diffuse components. Direct rays start at the face centre with no normal offset; the originating face is excluded by the intersection-distance threshold $t > 0.001$ m, which prevents self-shading. The canopy path length is obtained from all intersections of the ray with each simplified canopy mesh: for each mesh the hits within $(0.001, d_{\max}]$ are collected; if the count is odd (the origin lies inside the canopy) the entry distance is taken as 0, otherwise the minimum hit distance is the entry distance, and the chord length in that mesh is the maximum hit distance minus the entry distance.

Sunshine hours are counted geometrically: when $\tau_{\text{DNI}} > 0.001$, $\cos\theta > 0$ and $I_{\text{DN}} > 0$, the sun is regarded as visible from the front side and the time step is accumulated. Rear-side sunshine is defined analogously with $-\cos\theta > 0$ and an unobstructed rear ray.

### 3.4 Domain of Applicability of the Simplified Occlusion

Both decomposed view factors and direct transmission are essentially a single ray per direction and do not include multiple scattering or diffuse re-distribution after transmission. The model therefore assumes:

1. the tree canopy is an optically homogeneous Beer-Lambert medium characterized by a single LAD and $k_c$;
2. the transmittance of translucent shading material is independent of incidence angle (fixed $\tau_{\text{mat}}$);
3. building surfaces are opaque and non-reflecting (ground reflection is handled analytically in Section 4.3).

---

## 4 Irradiance on Tilted Surfaces

The front-side total irradiance is the sum of direct, diffuse and ground-reflected components:

$$G_{\text{front}} = G_{\text{dir}} + G_{\text{diff,eff}} + G_{\text{gr}}$$

### 4.1 Direct Radiation

$$G_{\text{dir}} = I_{\text{DN}} \cdot \max(0, \cos\theta) \cdot \text{IAM}(\theta) \cdot \tau_{\text{DNI}}$$

When $I_{\text{DN}} \leq 0$, $\cos\theta \leq 0$ or $\tau_{\text{DNI}} \leq 0.001$, $G_{\text{dir}} = 0$.

### 4.2 Diffuse Radiation

First the full-hemisphere diffuse reference $G_{\text{diff,base}}$ on the tilted surface is evaluated (one of the two models below) and then weighted by the occlusion ratios $\kappa_i = F_i / F_{\text{geom}}^{\text{front}}$:

$$G_{\text{diff,eff}} = G_{\text{diff,base}} \left( \kappa_{\text{SVF}} + \kappa_{\text{TVF}} \cdot \tau_{\text{tree},l} + \kappa_{\text{TRVF}} \cdot \tau_{\text{mat}} \right)$$

Since $G_{\text{diff,base}}$ already contains the tilted-surface factor $(1+\cos\beta)/2$, the weights are occlusion ratios normalized by the geometric sky share visible from the face: an unobstructed face has $\kappa_{\text{SVF}} = 1$, so the tilted-surface diffuse reduces exactly to the standard isotropic or Perez reference; full obstruction gives $\kappa_{\text{SVF}} = 0$. The canopy diffuse transmission is $\tau_{\text{tree},l} = \exp(-k_c \cdot \text{LAD} \cdot l)$, with $l$ the **characteristic canopy thickness**, taken as the vertical extent of the joint bounding box of all simplified canopy meshes:

$$l = \max\left(0,\; Z_{\max} - Z_{\min}\right)$$

Directions blocked by opaque obstacles ($\kappa_{\text{OVF,opaque}}$) contribute nothing to diffuse radiation and hence do not appear in the expression.

**Isotropic model (Liu & Jordan, 1963)**:

$$G_{\text{diff,iso}} = I_{\text{DH}} \cdot \frac{1 + \cos\beta}{2}$$

**Perez anisotropic model (Perez et al., 1990)**:

$$G_{\text{diff,Perez}} = I_{\text{DH}} \left[ (1 - F_1)\frac{1 + \cos\beta}{2} + F_1 \frac{a}{b} + F_2 \sin\beta \right]$$

with

$$a = \max(0, \cos\theta), \qquad b = \max\!\left(\cos 85^{\circ},\; \cos Z\right)$$

Sky brightness $\varepsilon$ and atmospheric clarity $\Delta$:

$$\varepsilon = \frac{(I_{\text{DH}} + I_{\text{DN}})/I_{\text{DH}} + 5.535 \times 10^{-6} Z^3}{1 + 5.535 \times 10^{-6} Z^3}, \qquad \Delta = \frac{I_{\text{DH}} \, m}{1367}, \quad m = \frac{1}{\cos Z}$$

Circumsolar coefficient $F_1$ and horizon coefficient $F_2$:

$$F_1 = \max\!\left(0,\; f_{11} + f_{12}\Delta + f_{13} Z_{\text{rad}}\right) \cdot c_{\text{cs}}, \qquad F_2 = \left(f_{21} + f_{22}\Delta + f_{23} Z_{\text{rad}}\right) \cdot c_{\text{hb}}$$

where $Z_{\text{rad}} = Z\pi/180$, and $c_{\text{cs}}$, $c_{\text{hb}}$ are scaling factors for circumsolar and horizon brightening (default 1.0). Following Perez's original formulation only $F_1$ is clamped at zero; $F_2$ may be negative (representing horizon darkening). The coefficients $(f_{1j}, f_{2j})$ are selected from 8 bins of $\varepsilon$ (Perez et al., 1990, Table 1):

| Bin | $\varepsilon$ range | $f_{11}$ | $f_{12}$ | $f_{13}$ | $f_{21}$ | $f_{22}$ | $f_{23}$ |
|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| 1 | $<1.065$ | −0.008 | 0.588 | −0.062 | −0.060 | 0.072 | −0.022 |
| 2 | $1.065$– $1.230$ | 0.130 | 0.683 | −0.151 | −0.019 | 0.066 | −0.029 |
| 3 | $1.230$– $1.500$ | 0.330 | 0.487 | −0.221 | 0.055 | −0.064 | −0.026 |
| 4 | $1.500$– $1.950$ | 0.568 | 0.187 | −0.295 | 0.109 | −0.152 | −0.014 |
| 5 | $1.950$– $2.800$ | 0.873 | −0.392 | −0.362 | 0.226 | −0.462 | 0.001 |
| 6 | $2.800$– $4.500$ | 1.132 | −1.237 | −0.412 | 0.288 | −0.823 | 0.056 |
| 7 | $4.500$– $6.200$ | 1.060 | −1.600 | −0.359 | 0.264 | −1.127 | 0.131 |
| 8 | $\geq 6.200$ | 0.678 | −0.327 | −0.250 | 0.156 | −1.377 | 0.251 |

**Selection and fallback rules**:

1. If the Perez model is disabled, or $I_{\text{DH}} \leq 0$, the isotropic model is used;
2. If $Z \geq 90^{\circ}$, or $I_{\text{GH}} > 0$ with $I_{\text{DH}}/I_{\text{GH}} < \eta_{\text{dd}}$ (default 0.01), the Perez formulation becomes numerically unstable at low diffuse fractions, so the model falls back to isotropic;
3. When $\kappa_{\text{SVF}} < 0.3$, the visible sky patch is too small for anisotropy to be meaningful; the isotropic reference is used with the occlusion-ratio weighting (an engineering treatment for urban canyons).

### 4.3 Ground Reflection

The analytic ground-reflected irradiance without occlusion:

$$G_{\text{gr}} = I_{\text{GH}} \cdot \rho_g \cdot \frac{1 - \cos\beta}{2}$$

where $\rho_g$ is the ground albedo (default 0.2; grass ≈0.2, concrete ≈0.3, snow 0.6–0.8).

### 4.4 Total Irradiance

$$G_{\text{front}} = \max\!\left(0,\; G_{\text{dir}} + G_{\text{diff,eff}} + G_{\text{gr}}\right)$$

Hourly values are accumulated with the hourly time step: EPW hourly irradiance is numerically equal to the hourly mean W/m², so with a 1 h step the cumulative value equals Wh/m².

---

## 5 Bifacial PV Model

### 5.1 Rear-Side Irradiance

Rear irradiance combines ground reflection, sky diffuse, and (when the sun lies behind the module) direct beam, in view-factor form (the simplified engineering model of Marion et al., 2017):

$$G_{\text{rear}} = \left( I_{\text{GH}}\,\rho_g\,F_{r\to g}\,S_f + I_{\text{DH}}\,F_{r\to \text{sky}}\,\kappa_{\text{SVF,rear}} + \max(0, I_{\text{DN}})\max(0,\cos\theta_r)\,S_f \right) f_{\text{rg}}$$

with

$$F_{r\to g} = \frac{1+\cos\beta}{2}, \qquad F_{r\to \text{sky}} = \frac{1-\cos\beta}{2}$$

- $\cos\theta_r = (-\vec{n}) \cdot \vec{s}$ is the incidence cosine on the rear normal, non-zero only when the sun is behind the module;
- $\kappa_{\text{SVF,rear}} = F_{\text{SVF,rear}} / F_{\text{geom}}^{\text{rear}}$ is the rear sky occlusion ratio ($F_{\text{geom}}^{\text{rear}} = \beta/\pi$), obtained from rear ray tracing (Section 3.2); it equals 1 unobstructed, while for a horizontal module ($\beta=0$) the rear hemisphere contains no sky, $F_{r\to\text{sky}}=0$, and the term is zero. It does not use the $(1-F_{\text{SVF}})$ approximation, whose implicit assumption ("what is blocked from the front is visible from the rear") is physically wrong;
- $f_{\text{rg}}$ is an empirical rear-irradiance correction factor (default 1.0);
- $S_f$ is the **inter-row shading correction**, estimating how adjacent rows block ground-reflected and rear-incident direct radiation:

$$S_f = \text{clip}\!\left(\frac{1}{1 + 0.5\,(H/D)\sin\beta},\; 0.1,\; 1.0\right)$$

where $H$ is the module centroid height above ground and $D$ the row spacing. The larger the aspect ratio $H/D$ (denser rows, taller modules), the smaller $S_f$. When $D \leq 0.01$ m or $H \leq 0.01$ m (geometry undefined), $S_f = 1$.

**Scope note**: $S_f$ relies on the **regular infinite array** assumption (equal heights, uniform spacing, parallel rows, infinite horizontal ground). For arbitrary layouts the model infers $H$ and $D$ from the input geometry to minimize the mismatch, but it remains an engineering approximation. A rigorous treatment of rear ground-reflection occlusion would require casting rays from every rear face toward the ground and testing intersections with all module meshes — computationally expensive and requiring an explicit ground definition. For irregular arrays $D$ may be set to 100 m to disable the inter-row correction.

### 5.2 Rear-Side Power

Rear DC power uses the gross area, the front temperature-corrected efficiency and the bifaciality factor:

$$P_{\text{rear}} = G_{\text{rear}} \cdot A \cdot \eta(T_{\text{cell}}) \cdot \phi_{\text{bi}}$$

where $A$ is the gross area and $\phi_{\text{bi}}$ the bifaciality factor (rear/front efficiency ratio, default 0.7, typically 0.65–0.90). Because $\eta$ is already referenced to the gross area, `ActiveAreaRatio` is not applied again (passed as 1.0). The bifacial gain ratio is useful for reporting:

$$\text{BG} = \text{clip}\!\left(\frac{G_{\text{rear}}}{G_{\text{front}}}\,\phi_{\text{bi}},\; 0,\; 1\right)$$

Rear irradiance also enters the cell heat balance weighted by $\phi_{\text{bi}}$:

$$G_{\text{cell}} = G_{\text{front}} + \phi_{\text{bi}} \cdot G_{\text{rear}}$$

i.e. radiation absorbed on the rear of a bifacial module contributes to module heating.

### 5.3 Automatic Array-Geometry Inference

When the row spacing $D$ or module height $H$ is negative (default $-1$), both are inferred from the input geometry. Inference is performed **per module** (the mean of all face centers/normals of one module is one sample) so that face-to-face gaps inside a module are not mistaken for row spacing.

- **Module height**: $H = \overline{Z} - Z_{\min}$, clamped to $[0.1, 50]$ m;
- **Row spacing**: the horizontal projection of the mean normal defines the row-separation direction $\hat{r} = \text{normalize}(\bar{n}_x, \bar{n}_y, 0)$ (for a south-facing tilted array, adjacent rows are stacked along the horizontal normal projection while modules within a row are aligned perpendicular to it); module centers are projected onto $\hat{r}$, sorted, and the positive adjacent differences ($>0.01$ m) are collected; outliers are removed by the interquartile-range (IQR) criterion and the mean (or median if too few samples) is taken, clamped to $[0.5, 50]$ m;
- **Confidence**: from the coefficient of variation of the gaps, $\text{confidence} = \text{clip}(1 - 2\,\text{CV},\; 0.1,\; 1.0)$; on failure the defaults $D=2.0$ m and $H=1.0$ m are used.

---

## 6 Cell Temperature and Efficiency Correction

### 6.1 Faiman Model

When wind data are available, the Faiman (2008) heat-balance model is preferred:

$$T_{\text{cell}} = T_a + \frac{G_{\text{cell}}}{U_0 + U_1 v_w}$$

where $T_a$ is ambient temperature (°C), $v_w = \max(0, v_{\text{EPW}} \cdot f_w)$ is wind speed (m/s; $f_w$ is the wind-speed factor, default 1.0), and $U_0$, $U_1$ are mounting-dependent heat-loss coefficients:

| Mounting | $U_0$ [W/(m²·K)] | $U_1$ [W/(m²·K)/(m/s)] | Physical character |
|:---:|:---:|:---:|:---|
| FreeStanding | 25.0 | 6.84 | Best rear ventilation, lowest temperature |
| RoofMounted | 20.0 | 5.70 | Rear ventilation gap |
| BuildingIntegrated | 15.0 | 4.50 | Limited rear ventilation, highest temperature |
| Concentrator | 30.0 | 8.00 | Active cooling |

$U_0$ represents constant heat losses (conduction, natural convection, radiation) while $U_1 v_w$ represents wind-driven forced convection. The denominator is floored at 0.1 W/(m²·K).

### 6.2 NOCT Model

When wind speed is missing or "no wind correction" is selected, the NOCT model is used:

$$T_{\text{cell}} = T_a + \frac{\text{NOCT} - 20}{800} \cdot G_{\text{cell}} \cdot R_{\text{th}}$$

where NOCT is the nominal operating cell temperature under standard test conditions (800 W/m², 20 °C, 1 m/s; default 45 °C). Because NOCT is measured on reference modules of about 10% efficiency, whereas higher-efficiency modules convert more radiation into electricity and generate less heat, the temperature **rise** is scaled by a thermal ratio:

$$R_{\text{th}} = \text{clip}\!\left(\frac{1 - \eta_{\text{STC}}}{1 - \eta_{\text{ref}}},\; 0.5,\; 2.0\right)$$

where $\eta_{\text{ref}}$ is the reference efficiency at which NOCT was measured (default 0.10).

### 6.3 Model Selection

The unified temperature selector applies:

$$T_{\text{cell}} = \begin{cases} \text{Faiman}(T_a, G_{\text{cell}}, v_w, \text{mount}) & v_w > 0.01 \ \text{and}\ \text{mount} \neq \text{NoWindCorrection} \\[4pt] \text{NOCT}(T_a, G_{\text{cell}}, \text{NOCT}, \eta, \eta_{\text{ref}}) & \text{otherwise} \end{cases}$$

The threshold of 0.01 m/s distinguishes EPW missing values (clamped to 0 by the caller) from genuinely calm conditions: with missing wind the model reverts to NOCT instead of feeding $v_w=0$ into Faiman and producing unrealistically high temperatures. The core library also provides the Sandia empirical model $T_{\text{module}} = T_a + G\,e^{a + b v_w}$, $T_{\text{cell}} = T_{\text{module}} + (G/1000)\,\Delta T$ (King et al., 2004; defaults $a=-3.47$, $b=-0.0594$, $\Delta T=3$ °C) as a replaceable implementation.

### 6.4 Temperature-Corrected Efficiency

$$\eta(T_{\text{cell}}) = \eta_{\text{STC}} \cdot \max\!\left(0,\; 1 + \gamma\,(T_{\text{cell}} - 25)\right)$$

where $\eta_{\text{STC}}$ is the STC efficiency (default 0.20) and $\gamma$ the maximum-power temperature coefficient: if entered as a percentage (default $-0.4$ %/°C) then $\gamma = \gamma_{\%}/100$, otherwise the absolute value is used (e.g. $-0.004$ /°C). Typical crystalline-silicon values are $-0.35$ to $-0.45$ %/°C. With the temperature model disabled, $T_{\text{cell}}$ equals ambient temperature and the efficiency is not corrected.

### 6.5 DC Power

Front-side DC energy (hourly step):

$$E_{\text{DC,front}} = \frac{G_{\text{front}} \cdot A \cdot \eta(T_{\text{cell}})}{1000} \cdot (1 - f_{\text{loss}})$$

Rear side:

$$E_{\text{DC,rear}} = \frac{P_{\text{rear}}}{1000} \cdot (1 - f_{\text{loss}})$$

Total DC energy $E_{\text{DC}} = E_{\text{DC,front}} + E_{\text{DC,rear}}$. The system loss factor $f_{\text{loss}}$ (default 0.14, i.e. 14%) covers losses not explicitly modelled: soiling, mismatch, DC/AC wiring, connections, light-induced degradation, availability, snow and ageing. Shading, temperature, IAM, inverter losses and bifacial gain are already computed by the model and must **not** be included in $f_{\text{loss}}$.

---

## 7 Inverter and MPPT Model

### 7.1 String Configuration

In real PV systems the number of modules per string is fixed at installation and does not change hourly with operating temperature. The model determines the modules per string $N_s$ once at initialization under STC (when the input $N_s \leq 0$) and keeps it fixed through the hourly loop via a `ref` parameter, avoiding modification of a shared configuration object across components.

Let the MPPT window be $[V_{\min}, V_{\max}]$, the STC module parameters $V_{\text{mp}}, V_{\text{oc}}$, and the voltage temperature coefficients $\gamma_V$, $\gamma_{V_{\text{oc}}}$. With hard constraints that the cold ($-10$ °C) open-circuit voltage must not exceed the absolute limit and the hot ($70$ °C) operating voltage must not fall below the lower bound, the MPPT window centre is the target voltage:

$$N_{\max}^{\text{Voc}} = \left\lfloor \frac{V_{\max} + 100}{V_{\text{oc}}\left(1 + \gamma_{V_{\text{oc}}}(-10 - 25)\right)} \right\rfloor, \quad N_{\max}^{\text{STC}} = \left\lfloor \frac{V_{\max}}{V_{\text{mp}}} \right\rfloor$$

$$N_{\min}^{\text{hot}} = \left\lceil \frac{V_{\min}}{V_{\text{mp}}\left(1 + \gamma_V(70 - 25)\right)} \right\rceil, \quad N_{\text{mid}} = \left\lfloor \frac{(V_{\min}+V_{\max})/2}{V_{\text{mp}}} \right\rfloor$$

$$N_s = \max\!\left(1,\; \max\!\left(N_{\min}^{\text{hot}},\; \min\!\left(\min(N_{\max}^{\text{Voc}}, N_{\max}^{\text{STC}}),\; N_{\text{mid}}\right)\right)\right)$$

### 7.2 Voltage Window and Overvoltage Protection

Each hour the actual string voltages (operating point and open-circuit point) are corrected for cell temperature:

$$V_{\text{string}} = N_s \, V_{\text{mp}} \left[1 + \gamma_V (T_{\text{cell}} - 25)\right]$$

$$V_{\text{oc,string}} = N_s \, V_{\text{oc}} \left[1 + \gamma_{V_{\text{oc}}} (T_{\text{cell}} - 25)\right]$$

Protection logic:

1. **Start-up overvoltage protection**: if $V_{\text{oc,string}} > V_{\max} + 100$ V (the inverter's absolute DC withstand limit lies above the MPPT maximum), the inverter refuses to start and the output is zero;
2. **MPPT window**: if $V_{\text{string}} < V_{\min}$ or $V_{\text{string}} > V_{\max}$, the fixed string cannot track the maximum power point and the output is zero.

### 7.3 PVWatts Part-Load Efficiency

DC–AC conversion follows the normalized PVWatts v5 efficiency curve (Dobos, 2012). The normalized DC input is:

$$\zeta = \frac{P_{\text{DC}}}{P_{\text{DC0}}}, \qquad P_{\text{DC0}} = \frac{P_{\text{ac,rated}}}{\eta_{\text{nom}}}$$

The part-load ratio is piecewise:

$$\text{PLR}(\zeta) = \begin{cases}
-0.0162\,\zeta - \dfrac{0.0059}{\zeta} + 0.9858, & 0.01 \leq \zeta \leq 1.2 \\[8pt]
\dfrac{\zeta}{0.01} \cdot \text{PLR}(0.01), & \zeta < 0.01 \\[8pt]
\text{PLR}(1.2) \cdot \left[1 - 0.05\,(\zeta - 1.2)\right], & \zeta > 1.2
\end{cases}$$

Within $\zeta \in [0.01, 1.2]$ the PLR is clamped to $[0,1]$. Since the polynomial equals 0.9637 at $\zeta = 1$, the operating efficiency is normalized by this reference so that the efficiency at rated power equals the nominal value:

$$\eta_{\text{op}} = \text{clip}\!\left(\frac{\eta_{\text{nom}} \cdot \text{PLR}}{0.9637},\; 0,\; 0.99\right), \qquad P_{\text{AC}} = P_{\text{DC}} \cdot \eta_{\text{op}}$$

When `EnableInverterModel = false`, $P_{\text{AC}} = P_{\text{DC}}$ directly.

### 7.4 Clipping and Tare Loss

- **AC clipping**: the maximum permitted AC power is $P_{\text{AC,max}} = P_{\text{ac,rated}} \cdot r_{\text{clip}}$ ($r_{\text{clip}}$ default 1.0). If $P_{\text{AC}} > P_{\text{AC,max}}$, $P_{\text{AC}}$ is set to $P_{\text{AC,max}}$ and the clipping loss recorded:
$$P_{\text{clip}} = P_{\text{AC}} - P_{\text{AC,max}}$$
- **Tare loss**: if $P_{\text{DC}} \leq 0$ the output is zero; if $P_{\text{AC}} < P_{\text{tare}}$ (default 5 W, control-electronics night load), the output is set to zero to avoid negative energy accumulation.

### 7.5 Hourly Aggregation and Per-Face Allocation

System-level AC conversion is performed hourly on the whole system: the total hourly DC energy gives the average DC power

$$P_{\text{DC,h}} = \frac{E_{\text{DC}}(h) \cdot 1000}{\Delta t_h}$$

from which $P_{\text{AC,h}}$ follows from Sections 7.2–7.4, giving system hourly AC energy $E_{\text{AC}}(h) = P_{\text{AC,h}}/1000 \cdot \Delta t_h$. Per-face AC output is allocated proportionally using the system conversion factor at that hour:

$$f_{\text{AC}}(h) = \frac{P_{\text{AC,h}}}{P_{\text{DC,h}}}, \qquad E_{\text{AC},i}(h) = f_{\text{AC}}(h) \cdot E_{\text{DC},i}(h)$$

Inverter loss (accumulated as $\sum_h \max(0, E_{\text{DC}} - E_{\text{AC}})$) and clipping loss are recorded separately.

---

## 8 System Operation and Time Handling

- **Time range and year wrap**: the time settings specify the start and end hour-of-year (HOY). If the end HOY is smaller than the start HOY, the period wraps across the year boundary and is enumerated modulo the number of hours:
$$\text{hoy}_k = (\text{hoy}_{\text{start}} + k) \bmod N_{\text{hours}}, \qquad k = 0, \dots, N-1$$
- **Night and zero-radiation periods**: when $I_{\text{DN}} \leq 0$ and $I_{\text{DH}} \leq 0$, or SPA fails, or $Z \geq 90.8334^{\circ}$, zero is still written into all hourly arrays to keep the hourly series aligned (in particular the front and rear arrays have identical length), and the cell temperature is recorded as ambient temperature.
- **EPW contract**: the present implementation uses hourly EPW records as the input basis (each record represents 1 h interval-mean irradiance, sampled at the mid-point of the full hour plus 30 min); the time step $\Delta t_h$ is taken from the EPW record time-step information.
- **System loss**: $f_{\text{loss}}$ is clamped to $[0,1]$ with a multiplier $1 - f_{\text{loss}}$ applied to both front and rear DC energy.

---

## 9 Program Implementation

### 9.1 Workflow

1. **Parameter parsing**: read EPW, ObstacleSet, measurement surfaces (Breps) and the settings objects; default configurations are used when absent.
2. **Meshing**: for each valid face of each Brep, `FaceMesher.CreateGriddedMesh` generates a regular grid at resolution $r_{\text{grid}}$ (default 0.5 m); normals are unified with `BrepMeshing.ShouldFlipNormals`; face centre, normal, area and tilt angle are extracted per face element.
3. **Obstacle assembly**: the ObstacleSet provides the view-factor meshes (opaque + tree detail + translucent) and the direct-transmission meshes; the PV meshes are merged into the opaque obstacle set for direct calculation.
4. **Geometry inference**: if bifacial mode is enabled and $D$ or $H$ is negative, they are inferred as in Section 5.3.
5. **View factors**: `CalculateSVF` computes the four front decomposed view factors normalized by the total sky-hemisphere sample count; in bifacial mode `CalculateRearSVF` computes the four rear ones with the same denominator (a horizontal face has zero rear sky view factor). Parallelization is over panels, with an exception guard inside `Parallel.For` that falls back to "fully occluded" (sky view factor set to 0, obstacle view factors set to the geometric share).
6. **Hourly loop**: night test → SPA → sun vector → batched direct transmission factors → per-face irradiance, rear irradiance, cell temperature, efficiency, DC energy → system-level inverter conversion → per-face AC allocation.
7. **Result assembly**: results are written into `RadiationSimulationResult` and exported with the invariant culture (`InvariantCulture`) to categorized files in the output folder; reader components test triangular entries and clean empty entries so that hourly series stay consistent.

### 9.2 Numerical and Implementation Details

- Solar position and illumination angles are explicitly converted between SI units and degrees/radians; all cosines/sines are clamped to avoid domain errors in $\arccos$;
- The direct transmission factor is computed in batch in parallel by `HumanExposureModel.CalculateDNIExposureFactorsBatch`, called with body height 0 and sample count 1, so the ray origin is the face centre itself with no normal offset; self-intersection is excluded by the $t > 0.001$ m threshold, and the maximum trace distance equals the shadow-ray limit;
- Occlusion tests use RhinoCommon `Intersection.MeshRay` (distances accepted in $(0.001, d_{\max}]$); canopy path lengths use `Intersection.MeshLine` to collect all intersections and apply the odd/even entry rule;
- The shadow-ray offset (default 0.001 m) shifts the origin along the sun direction and is used for the binary rear-sunshine test and the no-transmission fallback branch; the SVF ray offset (default 0.01 m) shifts the origin along the face normal and is used for view-factor rays;
- Cell temperature and efficiency are computed per face (each face has its own irradiance, occlusions and rear irradiance), while the system-level inverter conversion uses the arithmetic mean of face temperatures as the string temperature input;
- Fallback guards: Faiman denominator floor 0.1, NOCT thermal ratio clamped to $[0.5, 2.0]$, efficiency correction factor non-negative, incidence cosine clamped to $[-1,1]$, and all final irradiances non-negative.

### 9.3 Result Categories

Results are organized by physical category: geometry (mesh, face centres, normals, areas, tilt angles, sun vectors), view (front/rear SVF and decomposed view factors), sun radiation (sunshine hours, hourly and cumulative front/rear irradiance), PV module info (cell temperature, effective irradiance, clipping and inverter losses), DC (hourly and cumulative front/rear DC energy), AC (hourly and cumulative front/rear AC energy).

---

## 10 Parameter Summary

### 10.1 PV System Settings (PVSet)

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Enable Bifacial | — | — | false | Enable rear-side bifacial calculation |
| Grid Resolution | $r_{\text{grid}}$ | m | 0.5 | Face-mesh resolution |
| Efficiency | $\eta_{\text{STC}}$ | — | 0.20 | STC module efficiency (gross-area basis) |
| Active Area Ratio | $\phi_{\text{active}}$ | — | 0.9 | Retained parameter; not applied again because efficiency is gross-area based |
| Albedo | $\rho_g$ | — | 0.2 | Ground reflectance |
| Bifaciality Factor | $\phi_{\text{bi}}$ | — | 0.7 | Rear/front efficiency ratio |
| Row Spacing | $D$ | m | −1 (auto) | Row spacing; ≤0 triggers inference |
| Module Height | $H$ | m | −1 (auto) | Module centroid height; ≤0 triggers inference |
| Rear Gain Factor | $f_{\text{rg}}$ | — | 1.0 | Empirical rear-irradiance correction |
| IAM Coefficient | $b_0$ | — | 0.05 | Incidence-angle modifier coefficient |
| System Loss Factor | $f_{\text{loss}}$ | — | 0.14 | Aggregate system loss rate |

### 10.2 Temperature Model Settings (TempSet)

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Enable Temperature Model | — | — | true | Enable cell temperature and efficiency correction |
| NOCT | — | °C | 45 | Nominal operating cell temperature (clamped 30–80) |
| Temp Coefficient | $\gamma_{\%}$ or $\gamma$ | %/°C or 1/°C | −0.4 | Power temperature coefficient (clamped [−1, 0]) |
| Temp Coeff Is Percent | — | — | true | Whether the coefficient unit is %/°C |
| Wind Speed Factor | $f_w$ | — | 1.0 | Wind-speed scaling factor (floor 0.1) |
| Mounting Type | — | — | 0 (FreeStanding) | 0/1/2/3 = FreeStanding / RoofMounted / BuildingIntegrated / NoWindCorrection |
| NOCT Reference Efficiency | $\eta_{\text{ref}}$ | — | 0.10 | Reference efficiency at NOCT measurement (0.01–0.5) |

### 10.3 Inverter Settings (InvSet)

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Enable Inverter Model | — | — | true | Enable DC–AC conversion and MPPT |
| Rated AC Power | $P_{\text{ac,rated}}$ | W | 10000 | Inverter rated AC power (floor 100) |
| Nominal Efficiency | $\eta_{\text{nom}}$ | — | 0.96 | Nominal efficiency (clamped 0.85–0.999) |
| MPPT Min Voltage | $V_{\min}$ | V | 200 | Minimum MPPT DC voltage |
| MPPT Max Voltage | $V_{\max}$ | V | 800 | Maximum MPPT DC voltage (≥ $V_{\min}+10$) |
| Clipping Ratio | $r_{\text{clip}}$ | — | 1.0 | Clipping-limit multiplier (floor 0.5) |
| Night Tare Loss | $P_{\text{tare}}$ | W | 5 | Night tare-loss threshold |
| Nominal Vmp | $V_{\text{mp}}$ | V | 35 | Module STC maximum-power voltage |
| Temp Coeff Voltage | $\gamma_V$ | 1/°C | −0.004 | Vmp temperature coefficient (clamped [−0.01, 0]) |
| Nominal Voc | $V_{\text{oc}}$ | V | 42 | Module STC open-circuit voltage |
| Temp Coeff Voc | $\gamma_{V_{\text{oc}}}$ | 1/°C | −0.003 | Voc temperature coefficient (clamped [−0.01, 0]) |

### 10.4 Sky Model Settings (SkySet)

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| Use Perez Model | — | — | false | false uses isotropic sky |
| Horizon Coefficient | $c_{\text{hb}}$ | — | 1.0 | Horizon-brightening scaling |
| Circumsolar Coefficient | $c_{\text{cs}}$ | — | 1.0 | Circumsolar-brightening scaling |
| Diffuse Ratio Threshold | $\eta_{\text{dd}}$ | — | 0.01 | Fallback to isotropic when DHI/GHI is below this (0.001–1.0) |

### 10.5 Raytracing Settings (RaySet)

| Parameter | Symbol | Unit | Default | Description |
|:---|:---:|:---:|:---:|:---|
| SVF Sample Count | $N$ | — | 500 | Number of hemisphere sample directions (10–10000) |
| SVF Ray Offset | $d_{\text{off}}$ | m | 0.01 | Normal offset of view-factor rays |
| Shadow Ray Offset | — | m | 0.001 | Offset of direct shadow rays |
| Max Trace Distance | $d_{\max}$ | m | 10000 | Maximum trace distance for shadow rays and view-factor rays |

### 10.6 Obstacle-Set Parameters (ObstacleSet)

| Parameter | Symbol | Unit | Default / example | Description |
|:---|:---:|:---:|:---:|:---|
| Extinction Coefficient | $k_c$ | — | 0.5 | Canopy extinction coefficient for direct and diffuse Beer-Lambert transmission |
| Leaf Area Density | LAD | m²/m³ | — | Leaf area density, jointly determining transmission with $k_c$ |
| Translucent Transmittance | $\tau_{\text{mat}}$ | — | 0.05 | Material transmittance of translucent shades |
| Tree Canopy Meshes | — | — | — | Used only for path length $s$ and characteristic thickness $l$; not classified as occluder |

---

## 11 References

1. ASHRAE. *ASHRAE Handbook — HVAC Applications*, Chapter 35: Solar Energy Use. American Society of Heating, Refrigerating and Air-Conditioning Engineers.
2. Campbell, G. S., & Norman, J. M. (1998). *An Introduction to Environmental Biophysics* (2nd ed.). Springer.
3. Dobos, A. P. (2012). *PVWatts Version 5 Manual*. NREL/TP-6A20-62641. National Renewable Energy Laboratory.
4. Faiman, D. (2008). Assessing the outdoor operating temperature of photovoltaic modules. *Progress in Photovoltaics: Research and Applications*, 16(4), 307–315.
5. IEC. (2009). *IEC 60891: Photovoltaic devices — Procedures for temperature and irradiance corrections to measured I–V characteristics*.
6. IEC. (2016). *IEC 61215-1: Terrestrial photovoltaic (PV) modules — Design qualification and type approval — Part 1: Test requirements*.
7. King, D. L., Boyson, W. E., & Kratochvil, J. A. (2004). *Photovoltaic Array Performance Model*. SAND2004-3535. Sandia National Laboratories.
8. Liu, B. Y. H., & Jordan, R. C. (1963). The long-term average performance of flat-plate solar-energy collectors. *Solar Energy*, 7(2), 53–74.
9. Marion, B., MacAlpine, S., Saavedra, C., et al. (2017). *A Practical Irradiance Model for Bifacial PV Modules*. NREL/TP-6A20-67847. National Renewable Energy Laboratory.
10. Perez, R., Seals, R., Ineichen, P., Stewart, R., & Menicucci, D. (1987). A new simplified version of the Perez diffuse irradiance model for tilted surfaces. *Solar Energy*, 39(3), 221–231.
11. Perez, R., Ineichen, P., Seals, R., Michalsky, J., & Stewart, R. (1990). Modeling daylight availability and irradiance components from direct and global irradiance. *Solar Energy*, 44(5), 271–289.
12. Reda, I., & Andreas, A. (2004). Solar position algorithm for solar radiation applications. *Solar Energy*, 76(5), 577–589.
13. Ross, J. (1981). *The Radiation Regime and Architecture of Plant Stands*. Dr. W. Junk Publishers.
