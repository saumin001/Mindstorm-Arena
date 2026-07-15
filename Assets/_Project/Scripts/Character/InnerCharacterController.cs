using UnityEngine;
using UnityEngine.InputSystem;
using InnerDuel;
using InnerDuel.Input;
using InnerDuel.Audio;
using System.Collections;
using System;

namespace InnerDuel.Characters
{
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(Animator))]
    public class InnerCharacterController : MonoBehaviour
    {
        [Header("Character Setup")]
        public CharacterData characterData;
        [Tooltip("1 for Player1, 2 for Player2")] 
        public int playerID = 1;
        
        [Header("Movement Settings (Overrides Data if needed)")]
        public float moveSpeedMultiplier = 1f;
        public float jumpForceMultiplier = 1f;
        public float damageMultiplier = 1f;
        
        [Header("Jump Settings")]
        [SerializeField] private int maxJumpCount = 2;

        [Header("Combat References")]
        public Transform normalAttackPoint;
        public Transform attack1Point;
        public Transform attack2Point;
        public Transform attack3Point;
        public Transform projectileSpawnPoint;
        public LayerMask opponentLayer;
        
        [Header("Ground Check")]
        public Transform groundCheck;
        public float groundCheckRadius = 0.2f;
        public LayerMask groundLayer;
        
        [Header("Visuals")]
        public HealthBar healthBar;

        [Header("Hit State")]
        [Tooltip("Duration that blocks Attack/Skill input after taking damage.")]
        [SerializeField] private float hitStunDuration = 0.25f;

        [Header("Skill Fragment System")]
        [Tooltip("A fragment drops once when health crosses this ratio.")]
        [SerializeField, Range(0.1f, 0.9f)] private float skillDropHealthRatio = 0.5f;
        [SerializeField, Min(1f)] private float skillFragmentLifetime = 10f;
        
        // Components
        private Rigidbody2D rb;
        private Animator animator;
        private SpriteRenderer spriteRenderer;
        private InnerDuel.Core.StatusEffects.StatusEffectManager statusEffectManager;
        private InputManager inputManager;
        
        // State variables
        private float currentHealth;
        private bool isDead = false;
        private bool isGrounded = false;
        private bool isAttacking = false;
        private bool isBlocking = false;
        public bool isDashing = false;
        public bool canMove = true;
        private float controlLockUntil = 0f;
        private float lastBlockStartTime = 0f;
        private float hitStunTimer = 0f;
        private int attackActionToken = 0;

        // Public Properties for Abilities & UI
        public bool IsBlocking => isBlocking;
        public bool IsDashing => isDashing;
        public bool IsHitStunned => hitStunTimer > 0f;
        public float CurrentHealth => currentHealth;
        public float MaxHealth => characterData != null ? characterData.maxHealth : 100f;
        public float LastBlockStartTime => lastBlockStartTime;
        public event Action<float, float> OnHealthChanged;
        public event Action OnSkillStateChanged;
        public event Action<string> OnSkillFeedback;

        private readonly bool[] unlockedSkills = { true, true, true };
        private int initiallyLockedSkillIndex = -1;
        private int lostSkillIndex = -1;
        private bool skillFragmentDropped;
        private SkillFragment activeSkillFragment;
        
        // Input Buffers
        private Vector2 moveInput;
        private bool jumpQueued;
        private int currentJumpCount = 0;
        
        // Timers
        private float normalAttackCooldown = 0f;
        private float attack1Cooldown = 0f;
        private float attack2Cooldown = 0f;
        private float attack3Cooldown = 0f;
        private float dashCooldown = 0f;
        private float blockCooldown = 0f;
        private float invincibilityTimer = 0f;
        private float invincibilityDuration = 0.2f;
        
        // Abilities list
        private System.Collections.Generic.List<BaseCharacterAbility> abilities = new System.Collections.Generic.List<BaseCharacterAbility>();

        // Animator Parameters Cache
        private int animMoveSpeed;
        private int animIsGrounded;
        private int animVerticalSpeed;
        private int animIsAttacking;
        private int animIsBlocking;
        private int animIsDead;
        private int animHit;
        private int animNormalAttack;
        private int animAttack1;
        private int animAttack2;
        private int animAttack3;

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            animator = GetComponent<Animator>();
            spriteRenderer = GetComponent<SpriteRenderer>();
            statusEffectManager = GetComponent<InnerDuel.Core.StatusEffects.StatusEffectManager>();
            if (GetComponent<CharacterAnimationAudioEvents>() == null)
            {
                gameObject.AddComponent<CharacterAnimationAudioEvents>();
            }
            
            // Ensure StatusEffectManager
            if (statusEffectManager == null)
                statusEffectManager = gameObject.AddComponent<InnerDuel.Core.StatusEffects.StatusEffectManager>();

            // Auto-setup Transforms if missing
            SetupTransforms();
            
            // Initialize Animation Hashes
            animMoveSpeed = Animator.StringToHash("MoveSpeed");
            animIsGrounded = Animator.StringToHash("IsGrounded");
            animVerticalSpeed = Animator.StringToHash("VerticalSpeed");
            animIsAttacking = Animator.StringToHash("IsAttacking");
            animIsBlocking = Animator.StringToHash("IsBlocking");
            animIsDead = Animator.StringToHash("IsDead");
            animHit = Animator.StringToHash("Hit");
            animNormalAttack = Animator.StringToHash("NormalAttack");
            animAttack1 = Animator.StringToHash("Attack1");
            animAttack2 = Animator.StringToHash("Attack2");
            animAttack3 = Animator.StringToHash("Attack3");

            // Initialize Data
            if (characterData != null)
            {
                InitializeFromData();
            }
            else
            {
                currentHealth = 100f;
                NotifyHealthChanged();
            }
        }
        
        private void Start()
        {
            // Initialize Input Manager
            inputManager = InputManager.InstanceSafe();

            // Ensure character-specific ability exists even when characters are spawned
            // directly by GameManager (without going through CharacterFactory).
            EnsureUniqueAbilityForCharacter();
            
            // Warning for missing ground layer removed per user request
            if (healthBar != null)
            {
                healthBar.SetMaxHealth(MaxHealth);
                healthBar.SetHealth(currentHealth, true);
            }
            
            SetupOpponentLayer();

            NotifyHealthChanged();
            
            // Collect Abilities
            abilities.AddRange(GetComponents<BaseCharacterAbility>());
            foreach (var ability in abilities)
            {
                ability.Initialize(this, characterData);
            }
        }

        private void EnsureUniqueAbilityForCharacter()
        {
            if (characterData == null) return;

            switch (characterData.type)
            {
                case CharacterType.Discipline:
                    if (GetComponent<Ability_DisciplineParry>() == null)
                    {
                        gameObject.AddComponent<Ability_DisciplineParry>();
                    }
                    break;
                case CharacterType.Spontaneity:
                    if (GetComponent<Ability_SpontaneityDash>() == null)
                    {
                        gameObject.AddComponent<Ability_SpontaneityDash>();
                    }
                    break;
                case CharacterType.Reason:
                    if (GetComponent<Ability_LogicArcher>() == null)
                    {
                        gameObject.AddComponent<Ability_LogicArcher>();
                    }
                    break;
                case CharacterType.Creativity:
                    if (GetComponent<Ability_Creative>() == null)
                    {
                        gameObject.AddComponent<Ability_Creative>();
                    }
                    break;
                case CharacterType.Emotion:
                    if (GetComponent<Ability_EmotionAxe>() == null)
                    {
                        gameObject.AddComponent<Ability_EmotionAxe>();
                    }
                    break;
            }
        }

        private void SetupTransforms()
        {
            if (groundCheck == null)
            {
                var go = new GameObject("GroundCheck");
                go.transform.SetParent(transform);
                
                float bottomY = -0.6f;
                BoxCollider2D boxCol = GetComponent<BoxCollider2D>();
                if (boxCol != null)
                {
                    bottomY = boxCol.offset.y - (boxCol.size.y / 2f);
                }
                
                go.transform.localPosition = new Vector3(0f, bottomY, 0f);
                groundCheck = go.transform;
            }

            if (normalAttackPoint == null)
            {
                var go = new GameObject("NormalAttackPoint");
                go.transform.SetParent(transform);
                go.transform.localPosition = new Vector3(1.0f, 0f, 0f);
                normalAttackPoint = go.transform;
            }

            if (attack1Point == null)
            {
                var go = new GameObject("Attack1Point");
                go.transform.SetParent(transform);
                go.transform.localPosition = new Vector3(0.8f, 0f, 0f);
                attack1Point = go.transform;
            }
            
            if (attack2Point == null)
            {
                var go = new GameObject("Attack2Point");
                go.transform.SetParent(transform);
                go.transform.localPosition = new Vector3(1.0f, 0f, 0f);
                attack2Point = go.transform;
            }
            
            if (attack3Point == null)
            {
                var go = new GameObject("Attack3Point");
                go.transform.SetParent(transform);
                go.transform.localPosition = new Vector3(1.2f, 0.5f, 0f); // Higher/Further
                attack3Point = go.transform;
            }
            
            if (projectileSpawnPoint == null)
            {
                 var go = new GameObject("ProjectileSpawnPoint");
                go.transform.SetParent(transform);
                go.transform.localPosition = new Vector3(1.0f, 0.5f, 0f);
                projectileSpawnPoint = go.transform;
            }
        }

        public void InitializeFromData()
        {
            if (characterData == null) return;
            
            // Stats
            currentHealth = characterData.maxHealth;
            if (healthBar != null)
            {
                healthBar.SetMaxHealth(MaxHealth);
                healthBar.SetHealth(currentHealth, true);
            }
            NotifyHealthChanged();
            
            // Visuals
            if (characterData.defaultSprite != null && spriteRenderer != null)
            {
                spriteRenderer.sprite = characterData.defaultSprite;
            }
            
            if (characterData.animatorController != null && animator != null)
            {
                animator.runtimeAnimatorController = characterData.animatorController;
            }
        }

        private void Update()
        {
            if (isDead) return;

            UpdateTimers();
            HandleInput();
            UpdateAnimator();
            
            // Ability Updates
            foreach (var ability in abilities) ability.OnUpdate();
        }

        private void FixedUpdate()
        {
            if (isDead) return;

            CheckGround();
            HandleMovement();
        }

        private void UpdateTimers()
        {
            if (normalAttackCooldown > 0) normalAttackCooldown -= Time.deltaTime;
            if (attack1Cooldown > 0) attack1Cooldown -= Time.deltaTime;
            if (attack2Cooldown > 0) attack2Cooldown -= Time.deltaTime;
            if (attack3Cooldown > 0) attack3Cooldown -= Time.deltaTime;
            if (dashCooldown > 0) dashCooldown -= Time.deltaTime;
            if (blockCooldown > 0) blockCooldown -= Time.deltaTime;
            if (invincibilityTimer > 0) invincibilityTimer -= Time.deltaTime;
            if (hitStunTimer > 0) hitStunTimer -= Time.deltaTime;
        }

        private void HandleInput()
        {
            if (inputManager == null) return;

            // Movement Input
            moveInput = inputManager.GetMoveInput(playerID);

            // Stun Check
            if (statusEffectManager != null && statusEffectManager.HasEffect("Stun"))
            {
                moveInput = Vector2.zero;
                return;
            }

            // Jump
            bool jumpRequested = inputManager.GetButtonDown(playerID, "Jump");
            if (jumpRequested)
            {
                bool canJump = isGrounded || currentJumpCount < maxJumpCount;
                if (canMove && !isBlocking && canJump)
                {
                    jumpQueued = true;
                    Debug.Log($"[InnerDuel] Player {playerID} Jump Queued ({currentJumpCount + 1}/{maxJumpCount}).");
                }
            }

            // Attacks
            if (canMove && !isBlocking && !isDashing && !IsHitStunned) // Lock attack/skill while being hit
            {
                if (inputManager.GetButtonDown(playerID, "NormalAttack") && normalAttackCooldown <= 0)
                {
                    PerformNormalAttack();
                }
                else if (inputManager.GetButtonDown(playerID, "Attack1"))
                {
                    TryPerformUnlockedSkill(1, attack1Cooldown);
                }
                else if (inputManager.GetButtonDown(playerID, "Attack2"))
                {
                    TryPerformUnlockedSkill(2, attack2Cooldown);
                }
                else if (inputManager.GetButtonDown(playerID, "Attack3"))
                {
                    TryPerformUnlockedSkill(3, attack3Cooldown);
                }
            }

            // Dash
            if (characterData != null && characterData.canDash && inputManager.GetButtonDown(playerID, "Dash"))
            {
                if (!isDashing && dashCooldown <= 0 && canMove) PerformDash();
            }

            // Block
            if (characterData != null && characterData.canBlock)
            {
                bool blockHeld = inputManager.GetButton(playerID, "Block");
                if (blockHeld && !isAttacking && !isDashing)
                {
                    if (!isBlocking) StartBlocking();
                }
                else if (!blockHeld && isBlocking)
                {
                    StopBlocking();
                }
            }
        }

        private void TryPerformUnlockedSkill(int skillNumber, float remainingCooldown)
        {
            if (!IsSkillUnlocked(skillNumber))
            {
                OnSkillFeedback?.Invoke($"PLAYER {playerID}: SKILL {skillNumber} ({GetSkillKeyLabel(skillNumber)}) IS LOCKED");
                return;
            }

            if (remainingCooldown <= 0f)
            {
                PerformAttack(skillNumber);
            }
        }

        private void CheckGround()
        {
            bool wasGrounded = isGrounded;
            isGrounded = false;
            
            Collider2D[] hits = Physics2D.OverlapCircleAll(groundCheck.position, groundCheckRadius, groundLayer);
            foreach (var hit in hits)
            {
                // Ensure we don't ground on ourselves, triggers, or our own child hitboxes
                if (hit.gameObject != gameObject && !hit.isTrigger && !hit.transform.IsChildOf(transform))
                {
                    isGrounded = true;
                    break;
                }
            }

            // Fallback for character scaling/collider offsets that might prevent the overlap circle from hitting
            if (!isGrounded && rb != null)
            {
                if (Mathf.Abs(rb.linearVelocity.y) < 0.001f)
                {
                    isGrounded = true;
                }
            }

            if (isGrounded && !wasGrounded)
            {
                currentJumpCount = 0;
                Debug.Log($"[InnerDuel] Player {playerID} Landed.");
                PlayCharacterAudio(CharacterAudioAction.Land, 0.8f);
            }
        }

        private void HandleMovement()
        {
            // Jump Execution - check this before early returns to ensure it's not missed 
            // if an attack/block starts in the same frame as the jump execution.
            if (jumpQueued)
            {
                bool canExecuteJump = isGrounded || currentJumpCount < maxJumpCount;
                if (!canExecuteJump)
                {
                    jumpQueued = false;
                    return;
                }

                float jumpForce = characterData != null ? characterData.jumpForce : 12f;
                jumpForce *= jumpForceMultiplier;
                
                rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f); // Reset Y velocity for consistent jump height
                rb.AddForce(Vector2.up * jumpForce, ForceMode2D.Impulse);
                
                currentJumpCount++;
                jumpQueued = false;
                isGrounded = false;
                
                if (animator != null && animator.runtimeAnimatorController != null) animator.SetBool(animIsGrounded, false);
                Debug.Log($"[InnerDuel] Player {playerID} Jump Executed ({currentJumpCount}/{maxJumpCount})!");
                PlayCharacterAudio(CharacterAudioAction.Jump, 0.9f);
            }

            // Control Lock (e.g. during Leap Attack)
            if (Time.time < controlLockUntil)
            {
                // Just apply gravity/drag, don't override X velocity
                return;
            }

            // Handle Hit Stun (Prevent movement while being hit)
            if (IsHitStunned)
            {
                // Let the velocity (knockback) take its course, maybe apply slight drag
                rb.linearVelocity = new Vector2(rb.linearVelocity.x * 0.98f, rb.linearVelocity.y);
                return;
            }

            // Stop movement if Blocking or Attacking (unless Dashing)
            if (isDashing)
            {
                // Allow the dash (either from controller or ability) to maintain its velocity
                return;
            }

            if (!canMove || isAttacking || isBlocking)
            {
                if (isGrounded)
                {
                    rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
                }
                else
                {
                    // Air drag
                    rb.linearVelocity = new Vector2(rb.linearVelocity.x * 0.95f, rb.linearVelocity.y);
                }
                return;
            }

            // Calculate Speed
            float speed = characterData != null ? characterData.moveSpeed : 5f;
            speed *= moveSpeedMultiplier;
            
            float targetVelocityX = moveInput.x * speed;
            
            // Air Control
            if (!isGrounded && characterData != null)
            {
                // Smoothly interpolate to target, but slower control in air
                 rb.linearVelocity = new Vector2(Mathf.Lerp(rb.linearVelocity.x, targetVelocityX, characterData.airControlMultiplier), rb.linearVelocity.y);
            }
            else
            {
                // Instant ground movement
                rb.linearVelocity = new Vector2(targetVelocityX, rb.linearVelocity.y);
            }

            // Facing Direction
            if (Mathf.Abs(moveInput.x) > 0.1f)
            {
                bool faceRight = moveInput.x > 0;
                FlipCharacter(faceRight);
            }
        }

        private void FlipCharacter(bool faceRight)
        {
            // For Player 2, default sprite might be facing Left. 
            // Standard convention: Sprite faces Right by default.
            // If sprite faces Left by default, invert logic.
            // Assuming standard Right-facing sprites:
            
            if (spriteRenderer != null)
            {
                spriteRenderer.flipX = !faceRight;
            }
            
            // Flip Attack Points
            float direction = faceRight ? 1f : -1f;
            UpdateAttackPoint(normalAttackPoint, direction);
            UpdateAttackPoint(attack1Point, direction);
            UpdateAttackPoint(attack2Point, direction);
            UpdateAttackPoint(attack3Point, direction);
            UpdateAttackPoint(projectileSpawnPoint, direction);
        }
        
        private void UpdateAttackPoint(Transform point, float direction)
        {
            if (point == null) return;
            Vector3 pos = point.localPosition;
            point.localPosition = new Vector3(Mathf.Abs(pos.x) * direction, pos.y, pos.z);
        }

        private void PerformNormalAttack()
        {
            isAttacking = true;
            canMove = false;
            rb.linearVelocity = new Vector2(0, rb.linearVelocity.y); // Stop moving when attacking
            int attackToken = ++attackActionToken;

            float damage = characterData != null ? characterData.normalAttackDamage : 8f;
            damage *= damageMultiplier;
            float range = characterData != null ? characterData.normalAttackRange : 0.8f;
            float cooldown = characterData != null ? characterData.normalAttackCooldown : 0.35f;

            normalAttackCooldown = cooldown;

            // Animation
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                animator.SetTrigger(animNormalAttack);
                animator.SetBool(animIsAttacking, true);
            }

            PlayCharacterAudio(CharacterAudioAction.NormalAttack);

            bool abilityHandlesAttackDamage = ShouldAbilityHandleAttackDamage();
            if (!abilityHandlesAttackDamage)
            {
                // Melee Hitbox
                StartCoroutine(MeleeAttackRoutine(0.15f, normalAttackPoint, range, damage, attackToken));
            }

            // Reset State - Use animation length or cooldown (whichever is shorter)
            float recoveryTime = Mathf.Min(cooldown * 0.6f, 0.25f); // 60% of cooldown or 0.25s max
            StartCoroutine(ResetAttackState(recoveryTime, attackToken));
            
            // Notify abilities
            foreach (var ability in abilities)
            {
                ability.OnAttack();
                ability.OnNormalAttack();
            }
        }

        private void PerformAttack(int attackIndex)
        {
            isAttacking = true;
            canMove = false;
            rb.linearVelocity = new Vector2(0, rb.linearVelocity.y); // Stop moving when attacking on ground
            int attackToken = ++attackActionToken;

            float damage = 10f;
            float range = 1f;
            float cooldown = 0.5f;
            Transform point = attack1Point;
            string triggerName = "Attack1";

            // Load data based on index
            if (characterData != null)
            {
                switch (attackIndex)
                {
                    case 1:
                        damage = characterData.attack1Damage;
                        range = characterData.attack1Range;
                        cooldown = characterData.attack1Cooldown;
                        point = attack1Point;
                        triggerName = "Attack1";
                        break;
                    case 2:
                        damage = characterData.attack2Damage;
                        range = characterData.attack2Range;
                        cooldown = characterData.attack2Cooldown;
                        point = attack2Point;
                        triggerName = "Attack2";
                        break;
                    case 3:
                        damage = characterData.attack3Damage;
                        range = characterData.attack3Range;
                        cooldown = characterData.attack3Cooldown;
                        point = attack3Point;
                        triggerName = "Attack3";
                        break;
                }
            }

            // Apply global damage multiplier
            damage *= damageMultiplier;

            // Set Cooldown
            switch (attackIndex)
            {
                case 1: attack1Cooldown = cooldown; break;
                case 2: attack2Cooldown = cooldown; break;
                case 3: attack3Cooldown = cooldown; break;
            }

            // Animation
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                animator.SetTrigger(triggerName);
                animator.SetBool(animIsAttacking, true);
            }

            CharacterAudioAction attackAction = CharacterAudioAction.Skill1;
            if (attackIndex == 2) attackAction = CharacterAudioAction.Skill2;
            else if (attackIndex == 3) attackAction = CharacterAudioAction.Skill3;
            PlayCharacterAudio(attackAction);

            // Notify abilities
            foreach (var ability in abilities)
            {
                ability.OnAttack();
                if (attackIndex == 1) ability.OnSkill1();
                else if (attackIndex == 2) ability.OnSkill2();
                else if (attackIndex == 3) ability.OnSkill3();
            }

            // Special Skill 3 Logic: Axe Dash (Emotion)
            if (attackIndex == 3 && characterData != null && characterData.type == CharacterType.Emotion)
            {
                StartCoroutine(AxeDashStabRoutine());
            }

            bool isAxeOrArcher = characterData != null && (characterData.type == CharacterType.Emotion || characterData.type == CharacterType.Reason);
            if (attackIndex == 3 && characterData != null && characterData.attack3LeapForce != Vector2.zero && !isAxeOrArcher && characterData.characterName != "Creative")
            {
                // Leap
                float dir = (spriteRenderer != null && spriteRenderer.flipX) ? -1f : 1f;
                Vector2 force = new Vector2(characterData.attack3LeapForce.x * dir, characterData.attack3LeapForce.y);
                rb.AddForce(force, ForceMode2D.Impulse);
                controlLockUntil = Time.time + characterData.attack3ControlLock;
            }

            bool abilityHandlesAttackDamage = ShouldAbilityHandleAttackDamage();
            if (!abilityHandlesAttackDamage)
            {
                // Special Logic: Projectile for built-in characters (Attack 1/3)
                bool isProjectile = (characterData != null && characterData.projectilePrefab != null && (attackIndex == 1 || attackIndex == 3));

                if (isProjectile)
                {
                    StartCoroutine(SpawnProjectileRoutine(0.2f, damage, 1, null, attackToken));
                }
                else
                {
                    // Melee Hitbox
                    StartCoroutine(MeleeAttackRoutine(0.2f, point, range, damage, attackToken));
                }
            }

            // Reset State - Use animation length or cooldown (whichever is shorter)
            float recoveryTime = Mathf.Min(cooldown * 0.7f, 0.35f); // 70% of cooldown or 0.35s max
            StartCoroutine(ResetAttackState(recoveryTime, attackToken));
        }

        private IEnumerator MeleeAttackRoutine(float delay, Transform point, float range, float damage, int attackToken)
        {
            yield return new WaitForSeconds(delay);

            if (point == null || attackToken != attackActionToken || IsHitStunned || isDead) yield break;
            
            Collider2D[] hits = Physics2D.OverlapCircleAll(point.position, range, opponentLayer);
            foreach (var hit in hits)
            {
                // Try InnerCharacterController
                var target = hit.GetComponent<InnerCharacterController>();
                if (target != null && !target.isDead)
                {
                    target.TakeDamage(damage);
                }
            }
        }

        public IEnumerator SpawnProjectileRoutine(float delay, float damage, int arrowCount = 1, GameObject overridePrefab = null, int attackToken = -1)
        {
            yield return new WaitForSeconds(delay);

            if (isDead || IsHitStunned) yield break;
            if (attackToken >= 0 && attackToken != attackActionToken) yield break;

            GameObject prefabToSpawn = overridePrefab != null ? overridePrefab : characterData.projectilePrefab;
            if (prefabToSpawn == null)
            {
                Debug.LogWarning($"[InnerDuel] No projectile prefab found for {characterData.type}. Skipping spawn.");
                yield break;
            }

            float dirX = (spriteRenderer != null && spriteRenderer.flipX) ? -1f : 1f;
            Debug.Log($"[InnerDuel] Spawning {arrowCount} projectiles for {characterData.type} (Facing: {(dirX > 0 ? "Right" : "Left")})");

            for (int i = 0; i < arrowCount; i++)
            {
                Vector2 spawnPos = projectileSpawnPoint != null ? projectileSpawnPoint.position : transform.position;
                Vector2 direction = new Vector2(dirX, 0);

                // Calculate spread angle for multi-shot (Skill 2)
                float angle = 0f;
                if (arrowCount > 1)
                {
                    // Center arrow is 0, others spread by 15 deg
                    angle = (i - (arrowCount - 1) / 2f) * 15f;
                }

                // Apply rotation to direction vector
                Quaternion rotation = Quaternion.Euler(0, 0, angle);
                Vector3 finalDirection = rotation * (Vector3)direction;

                // Instantiate with the correct rotation for visual consistency
                float lookAngle = Mathf.Atan2(finalDirection.y, finalDirection.x) * Mathf.Rad2Deg;
                Quaternion finalRotation = Quaternion.Euler(0, 0, lookAngle);

                GameObject projObj = Instantiate(prefabToSpawn, spawnPos, finalRotation);
                var coreProj = projObj.GetComponent<InnerDuel.Core.Projectile>();

                if (coreProj != null)
                {
                    if (characterData != null && characterData.projectileSpeed > 0f && characterData.characterName != "Creative")
                    {
                        coreProj.speed = characterData.projectileSpeed;
                    }

                    coreProj.Initialize(finalDirection, playerID, damage, opponentLayer);
                }
            }
        }

        private bool ShouldAbilityHandleAttackDamage()
        {
            if (abilities.Count == 0)
            {
                abilities.AddRange(GetComponents<BaseCharacterAbility>());
            }

            foreach (var ability in abilities)
            {
                if (ability is Ability_LogicArcher || ability is Ability_Creative || ability is Ability_SpontaneityDash)
                {
                    return true;
                }
            }

            return false;
        }

        private IEnumerator ResetAttackState(float delay, int attackToken)
        {
            yield return new WaitForSeconds(delay);
            if (attackToken != attackActionToken) yield break;
            isAttacking = false;
            canMove = true;
            if (animator != null && animator.runtimeAnimatorController != null) animator.SetBool(animIsAttacking, false);
        }

        private void InterruptAttackByHit()
        {
            if (!isAttacking) return;

            attackActionToken++;
            isAttacking = false;
            canMove = true;

            if (animator != null && animator.runtimeAnimatorController != null)
                animator.SetBool(animIsAttacking, false);
        }

        private void PerformDash()
        {
            isDashing = true;
            canMove = false;
            dashCooldown = characterData.dashDuration + 0.5f; // Cooldown > Duration
            
            // Dash Force
            float dir = (spriteRenderer != null && spriteRenderer.flipX) ? -1f : 1f;
            float dashSpeed = characterData.moveSpeed * characterData.dashSpeedMultiplier;
            
            rb.linearVelocity = new Vector2(dir * dashSpeed, 0f); // Horizontal Dash

            PlayCharacterAudio(CharacterAudioAction.DashStart);
            foreach (var ability in abilities) ability.OnDash();

            StartCoroutine(ResetDashState(characterData.dashDuration));
        }

        private IEnumerator ResetDashState(float delay)
        {
            yield return new WaitForSeconds(delay);
            isDashing = false;
            canMove = true;
            rb.linearVelocity = Vector2.zero;
        }

        private void StartBlocking()
        {
            isBlocking = true;
            canMove = false;
            rb.linearVelocity = Vector2.zero;
            lastBlockStartTime = Time.time;
            if (animator != null && animator.runtimeAnimatorController != null) animator.SetBool(animIsBlocking, true);
            PlayCharacterAudio(CharacterAudioAction.BlockStart);
            foreach (var ability in abilities) ability.OnBlockStart();
        }

        private void StopBlocking()
        {
            isBlocking = false;
            canMove = true;
            if (animator != null && animator.runtimeAnimatorController != null) animator.SetBool(animIsBlocking, false);
            foreach (var ability in abilities) ability.OnBlockEnd();
        }

        public void TakeDamage(float damage)
        {
            if (isDead || invincibilityTimer > 0) return;

            // Notify abilities first (for parry/counter logic)
            foreach (var ability in abilities) ability.OnTakeDamage(damage);

            // Re-check invincibility (Abilities might have triggered a counter/parry that grants i-frames)
            if (invincibilityTimer > 0) return;

            // Re-check if still alive/valid after ability logic
            if (isDead) return;

            // Block Logic
            if (isBlocking)
            {
                damage *= 0.2f; // Block 80% damage
                PlayCharacterAudio(CharacterAudioAction.BlockImpact, 0.9f);
            }
            else
            {
                PlayCharacterAudio(CharacterAudioAction.Hurt);
            }
            
            float previousHealth = currentHealth;
            currentHealth = Mathf.Clamp(currentHealth - damage, 0f, MaxHealth);
            invincibilityTimer = invincibilityDuration;
            hitStunTimer = Mathf.Max(hitStunTimer, hitStunDuration);
            InterruptAttackByHit();

            TryDropSkillFragment(previousHealth);
            
            if (healthBar != null) healthBar.SetHealth(currentHealth);
            NotifyHealthChanged();
            
            // Animation
            if (animator != null && animator.runtimeAnimatorController != null) animator.SetTrigger(animHit);
            
            // Death Check
            if (currentHealth <= 0)
            {
                Die();
            }
        }

        public void TriggerCounterAttack()
        {
            // Grant I-Frames to negate the incoming damage that triggered this
            invincibilityTimer = 0.5f;

            // Reset block
            StopBlocking();
            
            // Perform instant attack (e.g. Attack 1)
            PerformAttack(1);
            
            Debug.Log($"[InnerDuel] {gameObject.name} triggered COUNTER ATTACK!");
        }

        private IEnumerator AxeDashStabRoutine()
        {
            // Bắt đầu lướt ngay lập tức
            isDashing = true;
            canMove = false;

            // Đảm bảo Root Motion không ghi đè vận tốc và chạy animation NGAY LẬP TỨC
            bool originalRootMotion = false;
            if (animator != null)
            {
                // Chạy luôn animation Skill3, không chờ transition (giảm delay)
                animator.Play("Skill3", 0, 0f);
                animator.speed = 0.7f; // Chỉnh tốc độ nhanh hơn một chút để thấy lướt
                originalRootMotion = animator.applyRootMotion;
                animator.applyRootMotion = false;
            }
            
            float dir = (spriteRenderer != null && spriteRenderer.flipX) ? -1f : 1f;
            
            // Sử dụng thông số từ data, nếu chưa có thì dùng mặc định (đảm bảo luôn lướt được)
            float dashSpeed = characterData.skill3DashSpeed > 0 ? characterData.skill3DashSpeed : 35f;
            float dashDuration = characterData.skill3DashDuration > 0 ? characterData.skill3DashDuration : 0.5f;
            float knockbackStrength = characterData.skill3Knockback > 0 ? characterData.skill3Knockback : 12f;

            Debug.Log($"[Skill3-Controller] Axe Dashing! Speed: {dashSpeed}, Direction: {dir}");
            
            float elapsed = 0f;
            bool hitEnemy = false;

            while (elapsed < dashDuration && !hitEnemy)
            {
                // Duy trì vận tốc lướt
                rb.linearVelocity = new Vector2(dir * dashSpeed, 0f);

                // Kiểm tra va chạm với kẻ địch
                Collider2D[] hits = Physics2D.OverlapCircleAll(attack3Point.position, characterData.attack3Range, opponentLayer);
                foreach (var hit in hits)
                {
                    var target = hit.GetComponent<InnerCharacterController>();
                    if (target != null && !target.isDead)
                    {
                        hitEnemy = true;
                        
                        // Gây sát thương
                        target.TakeDamage(characterData.attack3Damage);
                        
                        // Đẩy lùi (Knockback)
                        Rigidbody2D targetRb = target.GetComponent<Rigidbody2D>();
                        if (targetRb != null)
                        {
                            Vector2 knockbackForce = new Vector2(dir * knockbackStrength, 5f);
                            targetRb.linearVelocity = Vector2.zero;
                            targetRb.AddForce(knockbackForce, ForceMode2D.Impulse);
                        }

                        // Hiệu ứng
                        if (InnerDuel.Effects.ParticleEffectsManager.Instance != null)
                        {
                            InnerDuel.Effects.ParticleEffectsManager.Instance.PlayEffect("Hit", target.transform.position, Color.red);
                        }

                        // Nhảy tới frame kết thúc của animation để tạo cảm giác chém trúng
                        if (animator != null)
                        {
                            animator.speed = 1.0f;
                            animator.Play("Skill3", 0, 0.8f); // Nhảy tới 80% (đoạn đâm mạnh nhất)
                            animator.applyRootMotion = originalRootMotion;
                        }

                        // Tăng thời gian dừng hình để người chơi thấy rõ va chạm (Hit-stop)
                        rb.linearVelocity = Vector2.zero;
                        yield return new WaitForSeconds(0.5f); 
                        break;
                    }
                }
                yield return null;
                elapsed += Time.deltaTime;
            }

            // Dừng lướt và trả lại trạng thái
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            isDashing = false;

            if (animator != null)
            {
                animator.speed = 1.0f;
                animator.applyRootMotion = originalRootMotion;
            }

            yield return new WaitForSeconds(0.3f);
            canMove = true;
        }

        private void SetupOpponentLayer()
        {
            // If the layer bits are 0 (not set in inspector), auto-assign them
            if (opponentLayer.value == 0)
            {
                if (playerID == 1)
                    opponentLayer = LayerMask.GetMask("Player2");
                else if (playerID == 2)
                    opponentLayer = LayerMask.GetMask("Player1");
                
                Debug.Log($"[InnerCharacterController] Auto-assigned opponentLayer for Player {playerID}: {LayerMask.LayerToName(Mathf.RoundToInt(Mathf.Log(opponentLayer.value, 2)))}");
            }
        }

        public void PauseAnimator(float duration)
        {
            StartCoroutine(PauseAnimatorRoutine(duration));
        }

        private IEnumerator PauseAnimatorRoutine(float duration)
        {
            if (animator != null)
            {
                float originalSpeed = animator.speed;
                animator.speed = 0;
                yield return new WaitForSeconds(duration);
                animator.speed = originalSpeed;
            }
        }

        public void ResetSkillFragmentStateForMatch()
        {
            if (activeSkillFragment != null)
            {
                activeSkillFragment.CancelForMatchReset();
                activeSkillFragment = null;
            }

            for (int i = 0; i < unlockedSkills.Length; i++)
            {
                unlockedSkills[i] = true;
            }

            initiallyLockedSkillIndex = UnityEngine.Random.Range(0, unlockedSkills.Length);
            unlockedSkills[initiallyLockedSkillIndex] = false;
            lostSkillIndex = -1;
            skillFragmentDropped = false;
            OnSkillStateChanged?.Invoke();
        }

        public bool IsSkillUnlocked(int skillNumber)
        {
            int index = skillNumber - 1;
            return index >= 0 && index < unlockedSkills.Length && unlockedSkills[index];
        }

        public string GetSkillKeyLabel(int skillNumber)
        {
            if (playerID == 1)
            {
                switch (skillNumber)
                {
                    case 1: return "K";
                    case 2: return "L";
                    case 3: return "U";
                }
            }
            else
            {
                switch (skillNumber)
                {
                    case 1: return "NUM2";
                    case 2: return "NUM3";
                    case 3: return "NUM4";
                }
            }

            return "?";
        }

        public bool TryUnlockSkillFromFragment(out int unlockedSkillNumber)
        {
            unlockedSkillNumber = 0;

            int selectedIndex = -1;
            if (initiallyLockedSkillIndex >= 0 && !unlockedSkills[initiallyLockedSkillIndex])
            {
                selectedIndex = initiallyLockedSkillIndex;
            }
            else
            {
                var candidates = new System.Collections.Generic.List<int>();
                for (int i = 0; i < unlockedSkills.Length; i++)
                {
                    if (!unlockedSkills[i] && i != lostSkillIndex)
                    {
                        candidates.Add(i);
                    }
                }

                if (candidates.Count == 0 && lostSkillIndex >= 0 && !unlockedSkills[lostSkillIndex])
                {
                    candidates.Add(lostSkillIndex);
                }

                if (candidates.Count > 0)
                {
                    selectedIndex = candidates[UnityEngine.Random.Range(0, candidates.Count)];
                }
            }

            if (selectedIndex < 0)
            {
                return false;
            }

            unlockedSkills[selectedIndex] = true;
            if (selectedIndex == initiallyLockedSkillIndex)
            {
                initiallyLockedSkillIndex = -1;
            }

            if (selectedIndex == lostSkillIndex)
            {
                lostSkillIndex = -1;
                if (activeSkillFragment != null)
                {
                    activeSkillFragment.CancelBecauseSkillWasRestored();
                    activeSkillFragment = null;
                }
            }

            unlockedSkillNumber = selectedIndex + 1;
            OnSkillStateChanged?.Invoke();
            OnSkillFeedback?.Invoke($"PLAYER {playerID} UNLOCKED SKILL {unlockedSkillNumber} ({GetSkillKeyLabel(unlockedSkillNumber)})");
            return true;
        }

        public bool TryRecoverLostSkill(int skillIndex, SkillFragment fragment)
        {
            if (fragment == null || fragment != activeSkillFragment || skillIndex != lostSkillIndex)
            {
                return false;
            }

            if (skillIndex < 0 || skillIndex >= unlockedSkills.Length)
            {
                return false;
            }

            unlockedSkills[skillIndex] = true;
            lostSkillIndex = -1;
            activeSkillFragment = null;
            OnSkillStateChanged?.Invoke();
            OnSkillFeedback?.Invoke($"PLAYER {playerID} RECOVERED SKILL {skillIndex + 1} ({GetSkillKeyLabel(skillIndex + 1)})");
            return true;
        }

        public void NotifySkillFragmentResolved(SkillFragment fragment, bool expired)
        {
            if (fragment == null || fragment != activeSkillFragment)
            {
                return;
            }

            activeSkillFragment = null;
            if (expired && lostSkillIndex >= 0)
            {
                OnSkillFeedback?.Invoke($"PLAYER {playerID}: SKILL FRAGMENT EXPIRED");
            }
        }

        private void TryDropSkillFragment(float previousHealth)
        {
            if (skillFragmentDropped || isDead || currentHealth <= 0f || MaxHealth <= 0f)
            {
                return;
            }

            float previousRatio = previousHealth / MaxHealth;
            float currentRatio = currentHealth / MaxHealth;
            if (previousRatio > skillDropHealthRatio && currentRatio <= skillDropHealthRatio)
            {
                DropRandomAvailableSkill();
            }
        }

        private void DropRandomAvailableSkill()
        {
            var available = new System.Collections.Generic.List<int>();
            for (int i = 0; i < unlockedSkills.Length; i++)
            {
                if (unlockedSkills[i])
                {
                    available.Add(i);
                }
            }

            if (available.Count == 0)
            {
                skillFragmentDropped = true;
                return;
            }

            lostSkillIndex = available[UnityEngine.Random.Range(0, available.Count)];
            unlockedSkills[lostSkillIndex] = false;
            skillFragmentDropped = true;
            ReleaseMovementForSkillFragmentContest();
            OnSkillStateChanged?.Invoke();
            OnSkillFeedback?.Invoke($"PLAYER {playerID} LOST SKILL {lostSkillIndex + 1} ({GetSkillKeyLabel(lostSkillIndex + 1)})");

            activeSkillFragment = SkillFragment.Spawn(this, lostSkillIndex, skillFragmentLifetime);
        }

        private void ReleaseMovementForSkillFragmentContest()
        {
            // Losing a skill is already the penalty. Do not also keep the character
            // immobile while the fragment travels to its landing position.
            hitStunTimer = 0f;
            controlLockUntil = Time.time;

            if (!isDead && !isBlocking && !isDashing)
            {
                canMove = true;
            }
        }

        private void Die()
        {
            if (isDead) return;
            isDead = true;
            canMove = false;
            rb.linearVelocity = Vector2.zero;
            
            if (animator != null && animator.runtimeAnimatorController != null) animator.SetBool(animIsDead, true);
            PlayCharacterAudio(CharacterAudioAction.Death);
            foreach (var ability in abilities) ability.OnDie();
            
            GameManager.Instance.OnCharacterDied(this);
        }

        public bool IsDead() => isDead;

        private void NotifyHealthChanged()
        {
            OnHealthChanged?.Invoke(currentHealth, MaxHealth);
        }

        private void UpdateAnimator()
        {
            if (animator == null || animator.runtimeAnimatorController == null) return;

            animator.SetFloat(animMoveSpeed, Mathf.Abs(rb.linearVelocity.x));
            animator.SetFloat(animVerticalSpeed, rb.linearVelocity.y);
            animator.SetBool(animIsGrounded, isGrounded);
        }

        private void PlayCharacterAudio(CharacterAudioAction action, float volumeMultiplier = 1f)
        {
            if (characterData == null) return;

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayCharacterActionSfx(characterData.type, action, volumeMultiplier);
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (groundCheck != null)
            {
                Gizmos.color = Color.green;
                Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
            }
            if (normalAttackPoint != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(normalAttackPoint.position, characterData != null ? characterData.normalAttackRange : 0.4f);
            }
            if (attack1Point != null)
            {
                Gizmos.color = Color.red;
                Gizmos.DrawWireSphere(attack1Point.position, characterData != null ? characterData.attack1Range : 0.5f);
            }
        }
#endif
    }
}
