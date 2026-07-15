using UnityEngine;

namespace InnerDuel.Characters
{
    /// <summary>
    /// Runtime-created pickup that represents a skill lost by a character.
    /// The owner can recover the lost skill; the opponent can unlock one of their own skills.
    /// </summary>
    public sealed class SkillFragment : MonoBehaviour
    {
        private const float DropAnimationDuration = 0.55f;
        private const float PickupDelay = 0.65f;
        private const float MinimumDropDistance = 1.8f;
        private const float MaximumDropDistance = 2.4f;

        private static Sprite cachedFragmentSprite;

        private InnerCharacterController owner;
        private int lostSkillIndex;
        private float lifetime;
        private float elapsed;
        private Vector3 startPosition;
        private Vector3 landingPosition;
        private Vector3 baseScale;
        private bool consumed;

        public static SkillFragment Spawn(InnerCharacterController owner, int lostSkillIndex, float lifetime)
        {
            if (owner == null)
            {
                return null;
            }

            GameObject fragmentObject = new GameObject($"SkillFragment_P{owner.playerID}_S{lostSkillIndex + 1}");
            SkillFragment fragment = fragmentObject.AddComponent<SkillFragment>();
            fragment.Initialize(owner, lostSkillIndex, lifetime);
            return fragment;
        }

        private void Initialize(InnerCharacterController fragmentOwner, int skillIndex, float fragmentLifetime)
        {
            owner = fragmentOwner;
            lostSkillIndex = skillIndex;
            lifetime = Mathf.Max(1f, fragmentLifetime);

            CalculateDropDirectionAndDistance(owner, out float dropDirection, out float dropDistance);
            startPosition = owner.transform.position + Vector3.up * 1.6f;
            landingPosition = owner.transform.position
                + Vector3.right * dropDirection * dropDistance
                + Vector3.up * 0.6f;

            transform.position = startPosition;
            transform.localScale = Vector3.one * 0.78f;
            baseScale = transform.localScale;

            SpriteRenderer spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            spriteRenderer.sprite = GetOrCreateFragmentSprite();
            spriteRenderer.color = owner.playerID == 1
                ? new Color(0.2f, 0.9f, 1f, 1f)
                : new Color(1f, 0.35f, 0.85f, 1f);
            spriteRenderer.sortingOrder = 1000;

            CircleCollider2D pickupCollider = gameObject.AddComponent<CircleCollider2D>();
            pickupCollider.isTrigger = true;
            pickupCollider.radius = 0.6f;

            Rigidbody2D body = gameObject.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            body.gravityScale = 0f;
            body.constraints = RigidbodyConstraints2D.FreezeRotation;
        }

        private static void CalculateDropDirectionAndDistance(
            InnerCharacterController fragmentOwner,
            out float direction,
            out float distance)
        {
            direction = fragmentOwner.transform.position.x >= 0f ? -1f : 1f;
            distance = 2f;

            InnerCharacterController closestOpponent = null;
            float closestHorizontalDistance = float.MaxValue;
            InnerCharacterController[] characters = Object.FindObjectsByType<InnerCharacterController>();

            foreach (InnerCharacterController character in characters)
            {
                if (character == null || character == fragmentOwner || character.IsDead())
                {
                    continue;
                }

                float horizontalDistance = Mathf.Abs(
                    character.transform.position.x - fragmentOwner.transform.position.x);
                if (horizontalDistance < closestHorizontalDistance)
                {
                    closestHorizontalDistance = horizontalDistance;
                    closestOpponent = character;
                }
            }

            if (closestOpponent == null)
            {
                return;
            }

            float deltaX = closestOpponent.transform.position.x - fragmentOwner.transform.position.x;
            if (Mathf.Abs(deltaX) > 0.05f)
            {
                direction = Mathf.Sign(deltaX);
            }

            // Keep the fragment outside the owner's collider while still placing it
            // in the contested space between the two fighters whenever possible.
            distance = Mathf.Clamp(
                closestHorizontalDistance * 0.4f,
                MinimumDropDistance,
                MaximumDropDistance);
        }

        private void Update()
        {
            if (consumed)
            {
                return;
            }

            elapsed += Time.deltaTime;

            if (elapsed < DropAnimationDuration)
            {
                float t = Mathf.Clamp01(elapsed / DropAnimationDuration);
                Vector3 position = Vector3.Lerp(startPosition, landingPosition, t);
                position.y += Mathf.Sin(t * Mathf.PI) * 0.8f;
                transform.position = position;
            }
            else
            {
                float bob = Mathf.Sin((elapsed - DropAnimationDuration) * 4f) * 0.12f;
                transform.position = landingPosition + Vector3.up * bob;
                transform.Rotate(0f, 0f, 90f * Time.deltaTime);

                float pulse = 1f + Mathf.Sin(elapsed * 6f) * 0.08f;
                transform.localScale = baseScale * pulse;
            }

            if (elapsed >= lifetime)
            {
                Expire();
            }
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            if (consumed || elapsed < PickupDelay)
            {
                return;
            }

            InnerCharacterController collector = other.GetComponentInParent<InnerCharacterController>();
            if (collector == null || collector.IsDead())
            {
                return;
            }

            if (collector == owner)
            {
                if (owner.TryRecoverLostSkill(lostSkillIndex, this))
                {
                    Consume();
                }

                return;
            }

            if (collector.TryUnlockSkillFromFragment(out _))
            {
                owner.NotifySkillFragmentResolved(this, false);
                Consume();
            }
        }

        public void CancelForMatchReset()
        {
            CancelWithoutOwnerNotification();
        }

        public void CancelBecauseSkillWasRestored()
        {
            CancelWithoutOwnerNotification();
        }

        private void Expire()
        {
            if (consumed)
            {
                return;
            }

            consumed = true;
            if (owner != null)
            {
                owner.NotifySkillFragmentResolved(this, true);
            }

            Destroy(gameObject);
        }

        private void Consume()
        {
            if (consumed)
            {
                return;
            }

            consumed = true;
            Destroy(gameObject);
        }

        private void CancelWithoutOwnerNotification()
        {
            if (consumed)
            {
                return;
            }

            consumed = true;
            owner = null;
            Destroy(gameObject);
        }

        private static Sprite GetOrCreateFragmentSprite()
        {
            if (cachedFragmentSprite != null)
            {
                return cachedFragmentSprite;
            }

            const int size = 48;
            const int center = size / 2;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "RuntimeSkillFragmentTexture",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color clear = new Color(0f, 0f, 0f, 0f);
            Color edge = new Color(1f, 1f, 1f, 1f);
            Color core = new Color(0.5f, 0.2f, 1f, 1f);
            Color inner = new Color(0.1f, 0.95f, 1f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int distance = Mathf.Abs(x - center) + Mathf.Abs(y - center);
                    Color color = clear;
                    if (distance <= 20)
                    {
                        color = distance >= 17 ? edge : Color.Lerp(inner, core, distance / 17f);
                    }

                    texture.SetPixel(x, y, color);
                }
            }

            texture.Apply(false, true);
            cachedFragmentSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                size);
            cachedFragmentSprite.name = "RuntimeSkillFragmentSprite";
            cachedFragmentSprite.hideFlags = HideFlags.HideAndDontSave;
            return cachedFragmentSprite;
        }
    }
}
