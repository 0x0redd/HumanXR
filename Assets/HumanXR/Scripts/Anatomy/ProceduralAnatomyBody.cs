using System.Collections.Generic;
using UnityEngine;

namespace HumanXR
{
    /// <summary>
    /// Low-poly, procedurally generated anatomical stand-in (bones, superficial muscle groups, major organs)
    /// driven directly by the reconstructed 3D joints. It keeps the pipeline testable end-to-end before
    /// licensed, rigged anatomy assets are imported (see <see cref="HumanoidRetargeter"/> for those).
    /// Geometry is schematic: positions are anatomically plausible, shapes are simplified.
    /// </summary>
    public class ProceduralAnatomyBody : MonoBehaviour
    {
        [SerializeField] Material skeletonMaterial;
        [SerializeField] Material muscleMaterial;
        [SerializeField] Material organMaterial;

        public IReadOnlyList<AnatomyPart> Parts => _parts;

        // Anchor points beyond the 17 COCO keypoints.
        enum A { Kp, ShoulderMid, HipMid, Neck, Head }

        abstract class Placement { public AnatomyPart Part; public abstract bool Update(BodyPose3D p, BodyProfile prof, out bool inferred); }

        /// <summary>Capsule between two joints, optionally a sub-range, offset toward the body's front/back.</summary>
        class Segment : Placement
        {
            public Kp From, To; public float Radius, Front, U0 = 0f, U1 = 1f;
            public override bool Update(BodyPose3D p, BodyProfile prof, out bool inferred)
            {
                inferred = p.Inferred[(int)From] || p.Inferred[(int)To];
                if (!p.Usable(From) || !p.Usable(To)) return false;
                Vector3 a = p[From], b = p[To];
                Vector3 axis = b - a; float len = axis.magnitude;
                if (len < 1e-3f) return false;
                axis /= len;
                Vector3 front = Vector3.ProjectOnPlane(p.Forward, axis);
                if (front.sqrMagnitude < 1e-4f) front = Vector3.ProjectOnPlane(p.Up, axis);
                front.Normalize();
                Vector3 s = a + axis * (len * U0), e = a + axis * (len * U1);
                var t = Part.transform;
                t.SetPositionAndRotation((s + e) * 0.5f + front * Front, Quaternion.LookRotation(front, axis));
                t.localScale = new Vector3(2 * Radius, (e - s).magnitude * 0.5f + Radius, 2 * Radius);
                return true;
            }
        }

        /// <summary>Ellipsoid in the torso frame; local metres for a reference body, scaled to the participant.</summary>
        class TorsoLocal : Placement
        {
            public Vector3 Pos, Size; public Vector3 Euler;
            public override bool Update(BodyPose3D p, BodyProfile prof, out bool inferred)
            {
                inferred = p.Inferred[(int)Kp.LeftHip] || p.Inferred[(int)Kp.RightHip];
                if (!p.HasTorso) return false;
                float sx = prof.WidthScale, sy = prof.HeightScale, sz = 0.5f * (sx + sy);
                var local = new Vector3(Pos.x * sx, Pos.y * sy, Pos.z * sz);
                var t = Part.transform;
                t.SetPositionAndRotation(p.ShoulderMid + p.TorsoRotation * local, p.TorsoRotation * Quaternion.Euler(Euler));
                t.localScale = new Vector3(Size.x * sx, Size.y * sy, Size.z * sz);
                return true;
            }
        }

        class AtPoint : Placement
        {
            public A Anchor; public Kp Joint; public float Diameter; public Vector3 Offset;
            public override bool Update(BodyPose3D p, BodyProfile prof, out bool inferred)
            {
                inferred = Anchor == A.Kp && p.Inferred[(int)Joint];
                if (Anchor == A.Kp && !p.Usable(Joint)) return false;
                if (Anchor != A.Kp && !p.HasTorso) return false;
                Vector3 c = Anchor switch
                {
                    A.Head => p.HeadCenter, A.Neck => p.Neck, A.ShoulderMid => p.ShoulderMid, A.HipMid => p.HipMid, _ => p[Joint]
                };
                var t = Part.transform;
                t.SetPositionAndRotation(c + p.TorsoRotation * Offset, p.TorsoRotation);
                t.localScale = Vector3.one * Diameter;
                return true;
            }
        }

        readonly List<AnatomyPart> _parts = new();
        readonly List<Placement> _placements = new();
        readonly Dictionary<AnatomyPart, bool> _inferred = new();
        readonly Dictionary<AnatomyPart, bool> _placed = new();

        public bool IsPlaced(AnatomyPart p) => _placed.TryGetValue(p, out bool v) && v;
        public bool IsInferred(AnatomyPart p) => _inferred.TryGetValue(p, out bool v) && v;

        static readonly Color Bone = new(0.93f, 0.90f, 0.82f), JointC = new(0.35f, 0.8f, 1f),
            Muscle = new(0.80f, 0.22f, 0.22f), MuscleDeep = new(0.65f, 0.15f, 0.2f),
            Heart = new(0.85f, 0.1f, 0.15f), Lung = new(0.95f, 0.6f, 0.65f), Liver = new(0.5f, 0.15f, 0.12f),
            Stomach = new(0.95f, 0.65f, 0.45f), Kidney = new(0.6f, 0.2f, 0.25f), Gut = new(0.95f, 0.75f, 0.55f),
            Brain = new(0.95f, 0.75f, 0.78f);

        void Awake() => Build();

        void Build()
        {
            // ---------------- Skeleton ----------------
            Point("skull", "Skull", AnatomySystem.Skeleton, Bone, "Protects the brain; formed by 22 bones in the adult.", A.Head, default, 0.19f);
            Point("cervical_spine", "Cervical spine", AnatomySystem.Skeleton, Bone, "Seven neck vertebrae (C1-C7) that support and move the head.", A.Neck, default, 0.06f, new Vector3(0, 0.02f, -0.04f));
            Torso("spine", "Vertebral column", AnatomySystem.Skeleton, Bone, "33 vertebrae; supports the trunk and protects the spinal cord.", new(0, -0.22f, -0.07f), new(0.045f, 0.62f, 0.045f));
            Torso("ribcage", "Rib cage", AnatomySystem.Skeleton, Bone, "12 pairs of ribs and the sternum; protects the heart and lungs and assists breathing.", new(0, -0.15f, 0f), new(0.30f, 0.32f, 0.21f));
            Torso("pelvis", "Pelvis", AnatomySystem.Skeleton, Bone, "Hip bones and sacrum; transfers the body's weight to the legs.", new(0, -0.48f, -0.01f), new(0.30f, 0.15f, 0.15f));
            Torso("clavicle_l", "Left clavicle", AnatomySystem.Skeleton, Bone, "Collarbone; the only bony link between the arm and the trunk.", new(-0.09f, 0.0f, 0.05f), new(0.17f, 0.022f, 0.022f));
            Torso("clavicle_r", "Right clavicle", AnatomySystem.Skeleton, Bone, "Collarbone; the only bony link between the arm and the trunk.", new(0.09f, 0.0f, 0.05f), new(0.17f, 0.022f, 0.022f));
            foreach (var (side, sh, el, wr, hip, kn, an) in Sides())
            {
                string L = side;
                Seg($"humerus_{L[0]}", $"{L} humerus", AnatomySystem.Skeleton, Bone, "Upper-arm bone, from the shoulder to the elbow.", sh, el, 0.017f, 0, related: new[] { sh, el });
                Seg($"radius_ulna_{L[0]}", $"{L} radius & ulna", AnatomySystem.Skeleton, Bone, "The two forearm bones; the radius rotates around the ulna to turn the palm.", el, wr, 0.015f, 0, related: new[] { el, wr });
                Seg($"femur_{L[0]}", $"{L} femur", AnatomySystem.Skeleton, Bone, "Thigh bone; the longest and strongest bone in the body.", hip, kn, 0.022f, 0, related: new[] { hip, kn });
                Seg($"tibia_fibula_{L[0]}", $"{L} tibia & fibula", AnatomySystem.Skeleton, Bone, "Lower-leg bones; the tibia carries most of the body weight.", kn, an, 0.019f, 0, related: new[] { kn, an });
                Point($"hand_{L[0]}", $"{L} hand", AnatomySystem.Skeleton, Bone, "27 bones: carpals, metacarpals and phalanges.", A.Kp, wr, 0.07f);
                Point($"foot_{L[0]}", $"{L} foot", AnatomySystem.Skeleton, Bone, "26 bones: tarsals, metatarsals and phalanges.", A.Kp, an, 0.07f);
            }
            foreach (Kp k in new[] { Kp.LeftShoulder, Kp.RightShoulder, Kp.LeftElbow, Kp.RightElbow, Kp.LeftWrist, Kp.RightWrist,
                                      Kp.LeftHip, Kp.RightHip, Kp.LeftKnee, Kp.RightKnee, Kp.LeftAnkle, Kp.RightAnkle })
                Point($"joint_{k}", Coco.Name(k) + " joint", AnatomySystem.Joint, JointC, JointInfo(k), A.Kp, k, 0.045f, related: new[] { k });

            // ---------------- Muscles (superficial groups) ----------------
            foreach (var (side, sh, el, wr, hip, kn, an) in Sides())
            {
                string L = side; float sx = side == "Left" ? -1 : 1;
                Point($"deltoid_{L[0]}", $"{L} deltoid", AnatomySystem.Muscle, Muscle, "Caps the shoulder; abducts the arm (raises it sideways) and assists flexion/extension.", A.Kp, sh, 0.11f, new Vector3(sx * 0.02f, -0.02f, 0), new[] { sh });
                Seg($"biceps_{L[0]}", $"{L} biceps brachii", AnatomySystem.Muscle, Muscle, "Flexes the elbow and supinates the forearm (turns the palm up).", sh, el, 0.032f, 0.022f, 0.15f, 0.9f, new[] { el });
                Seg($"triceps_{L[0]}", $"{L} triceps brachii", AnatomySystem.Muscle, MuscleDeep, "Extends (straightens) the elbow.", sh, el, 0.034f, -0.024f, 0.12f, 0.92f, new[] { el });
                Seg($"forearm_flexors_{L[0]}", $"{L} forearm flexors", AnatomySystem.Muscle, Muscle, "Flex the wrist and fingers (gripping).", el, wr, 0.028f, 0.012f, 0.05f, 0.75f, new[] { el, wr });
                Seg($"forearm_extensors_{L[0]}", $"{L} forearm extensors", AnatomySystem.Muscle, MuscleDeep, "Extend the wrist and fingers.", el, wr, 0.026f, -0.014f, 0.05f, 0.75f, new[] { el, wr });
                Seg($"quadriceps_{L[0]}", $"{L} quadriceps femoris", AnatomySystem.Muscle, Muscle, "Four muscles that extend the knee; rectus femoris also flexes the hip.", hip, kn, 0.058f, 0.03f, 0.08f, 0.95f, new[] { kn, hip });
                Seg($"hamstrings_{L[0]}", $"{L} hamstrings", AnatomySystem.Muscle, MuscleDeep, "Flex the knee and extend the hip.", hip, kn, 0.05f, -0.035f, 0.12f, 0.92f, new[] { kn, hip });
                Seg($"calf_{L[0]}", $"{L} gastrocnemius & soleus", AnatomySystem.Muscle, Muscle, "Calf muscles; plantar-flex the ankle (rise onto the toes).", kn, an, 0.045f, -0.03f, 0.05f, 0.6f, new[] { an, kn });
                Torso($"pectoralis_{L[0]}", $"{L} pectoralis major", AnatomySystem.Muscle, Muscle, "Brings the arm forward and across the chest; medially rotates the arm.", new(sx * 0.085f, -0.07f, 0.095f), new(0.15f, 0.12f, 0.045f), new[] { sh });
                Torso($"latissimus_{L[0]}", $"{L} latissimus dorsi", AnatomySystem.Muscle, MuscleDeep, "Pulls the arm down and back (extension, adduction, medial rotation).", new(sx * 0.10f, -0.24f, -0.075f), new(0.11f, 0.24f, 0.05f), new[] { sh });
                Torso($"oblique_{L[0]}", $"{L} external oblique", AnatomySystem.Muscle, MuscleDeep, "Rotates and side-bends the trunk; compresses the abdomen.", new(sx * 0.12f, -0.36f, 0.06f), new(0.07f, 0.18f, 0.07f));
                Torso($"gluteus_{L[0]}", $"{L} gluteus maximus", AnatomySystem.Muscle, Muscle, "Extends and laterally rotates the hip (standing up, climbing).", new(sx * 0.075f, -0.56f, -0.085f), new(0.14f, 0.15f, 0.09f), new[] { hip });
            }
            Torso("trapezius", "Trapezius", AnatomySystem.Muscle, Muscle, "Elevates, retracts and rotates the shoulder blades; supports the neck.", new(0, 0.0f, -0.075f), new(0.28f, 0.16f, 0.045f), new[] { Kp.LeftShoulder, Kp.RightShoulder });
            Torso("rectus_abdominis", "Rectus abdominis", AnatomySystem.Muscle, Muscle, "Flexes the trunk (sit-up) and supports the abdominal wall.", new(0, -0.33f, 0.095f), new(0.11f, 0.27f, 0.03f));

            // ---------------- Organs ----------------
            Point("brain", "Brain", AnatomySystem.Organ, Brain, "Central nervous system control centre (~1.4 kg).", A.Head, default, 0.15f, new Vector3(0, 0.015f, -0.005f));
            Torso("heart", "Heart", AnatomySystem.Organ, Heart, "Four-chambered pump in the middle mediastinum, slightly left of the midline.", new(-0.03f, -0.17f, 0.035f), new(0.10f, 0.12f, 0.085f), euler: new(0, 0, 25));
            Torso("lung_l", "Left lung", AnatomySystem.Organ, Lung, "Two lobes; smaller than the right lung to make room for the heart.", new(-0.085f, -0.13f, 0f), new(0.105f, 0.21f, 0.13f));
            Torso("lung_r", "Right lung", AnatomySystem.Organ, Lung, "Three lobes; gas exchange between air and blood.", new(0.085f, -0.13f, 0f), new(0.115f, 0.21f, 0.13f));
            Torso("liver", "Liver", AnatomySystem.Organ, Liver, "Largest internal organ (upper right abdomen): metabolism, bile, detoxification.", new(0.06f, -0.29f, 0.025f), new(0.21f, 0.10f, 0.12f), euler: new(0, 0, -10));
            Torso("stomach", "Stomach", AnatomySystem.Organ, Stomach, "Upper left abdomen; stores food and begins protein digestion.", new(-0.065f, -0.30f, 0.045f), new(0.10f, 0.11f, 0.07f), euler: new(0, 0, 30));
            Torso("kidney_l", "Left kidney", AnatomySystem.Organ, Kidney, "Filters blood and produces urine; retroperitoneal, beside the spine.", new(-0.06f, -0.35f, -0.05f), new(0.05f, 0.10f, 0.04f));
            Torso("kidney_r", "Right kidney", AnatomySystem.Organ, Kidney, "Sits slightly lower than the left because of the liver.", new(0.06f, -0.37f, -0.05f), new(0.05f, 0.10f, 0.04f));
            Torso("intestines", "Intestines", AnatomySystem.Organ, Gut, "Small and large intestine: digestion, absorption of nutrients and water.", new(0, -0.43f, 0.03f), new(0.22f, 0.15f, 0.10f));
        }

        static IEnumerable<(string, Kp, Kp, Kp, Kp, Kp, Kp)> Sides()
        {
            yield return ("Left", Kp.LeftShoulder, Kp.LeftElbow, Kp.LeftWrist, Kp.LeftHip, Kp.LeftKnee, Kp.LeftAnkle);
            yield return ("Right", Kp.RightShoulder, Kp.RightElbow, Kp.RightWrist, Kp.RightHip, Kp.RightKnee, Kp.RightAnkle);
        }

        static string JointInfo(Kp k) => k switch
        {
            Kp.LeftShoulder or Kp.RightShoulder => "Glenohumeral ball-and-socket joint: the most mobile joint in the body.",
            Kp.LeftElbow or Kp.RightElbow => "Hinge joint (flexion/extension) plus the radio-ulnar pivot for forearm rotation.",
            Kp.LeftWrist or Kp.RightWrist => "Condyloid joint: flexion, extension, radial and ulnar deviation.",
            Kp.LeftHip or Kp.RightHip => "Ball-and-socket joint; deeper and more stable than the shoulder.",
            Kp.LeftKnee or Kp.RightKnee => "Modified hinge joint stabilised by the cruciate and collateral ligaments.",
            _ => "Hinge joint (talocrural): dorsiflexion and plantar-flexion."
        };

        AnatomyPart Make(string id, string name, AnatomySystem sys, Color color, string desc, PrimitiveType shape, Kp[] related)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = id;
            go.transform.SetParent(transform, false);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = sys switch
            {
                AnatomySystem.Muscle => muscleMaterial, AnatomySystem.Organ => organMaterial, _ => skeletonMaterial
            };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.GetComponent<Collider>().isTrigger = true;
            var part = go.AddComponent<AnatomyPart>();
            part.Id = id; part.DisplayName = name; part.BodySystem = sys; part.BaseColor = color; part.Description = desc;
            part.RelatedJoints = related ?? System.Array.Empty<Kp>();
            _parts.Add(part);
            return part;
        }

        void Seg(string id, string name, AnatomySystem sys, Color c, string desc, Kp from, Kp to, float radius, float front,
                 float u0 = 0f, float u1 = 1f, Kp[] related = null)
        {
            var part = Make(id, name, sys, c, desc, PrimitiveType.Capsule, related);
            _placements.Add(new Segment { Part = part, From = from, To = to, Radius = radius, Front = front, U0 = u0, U1 = u1 });
        }

        void Torso(string id, string name, AnatomySystem sys, Color c, string desc, Vector3 pos, Vector3 size, Kp[] related = null, Vector3 euler = default)
        {
            var part = Make(id, name, sys, c, desc, PrimitiveType.Sphere, related);
            _placements.Add(new TorsoLocal { Part = part, Pos = pos, Size = size, Euler = euler });
        }

        void Point(string id, string name, AnatomySystem sys, Color c, string desc, A anchor, Kp joint, float diameter, Vector3 offset = default, Kp[] related = null)
        {
            var part = Make(id, name, sys, c, desc, PrimitiveType.Sphere, related);
            _placements.Add(new AtPoint { Part = part, Anchor = anchor, Joint = joint, Diameter = diameter, Offset = offset });
        }

        /// <summary>Moves every part to the current pose. Visibility/alpha is applied by <see cref="AnatomyViewController"/>.</summary>
        public void UpdatePose(BodyPose3D pose, BodyProfile profile)
        {
            foreach (var pl in _placements)
            {
                bool ok = pl.Update(pose, profile, out bool inferred);
                _placed[pl.Part] = ok;
                _inferred[pl.Part] = inferred;
            }
        }
    }
}
