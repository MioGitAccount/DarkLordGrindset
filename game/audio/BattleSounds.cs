using Godot;

// What a unit's normal attack sounds like (UnitTemplate.AttackSound). The sound keys are
// "swing_<kind>" for the swing (melee), "shot_<kind>" for the release (ranged) and "hit_<kind>"
// for the impact; see docs/SOUND_LIST.md.
public enum AttackSound
{
	Auto,     // Bow for ranged units, Blade otherwise
	Blade,    // swords, daggers, spears
	Heavy,    // axes, hammers, clubs, big bodies
	Claw,     // claws and paws
	Bite,     // jaws and fangs
	Bow,
	Crossbow,
	Spell,    // magic bolt
}

// What a unit sounds like when it dies (UnitTemplate.BodySound): key "death_<kind>"
public enum BodySound
{
	Auto,   // Flesh
	Flesh,  // humans, orcs, imps, elves, dwarfs, frogs
	Beast,  // wolves, bears, crocodiles
	Bone,   // skeletons
	Stone,  // golems
	Wood,   // treants
	Insect, // spiders
	Egg,
}

// Turns battle events into sound effects (BattleScreen calls these at the matching animation frame)
public static class BattleSounds
{
	public static AttackSound AttackOf(Combatant unit)
	{
		var kind = unit?.Template?.AttackSound ?? AttackSound.Auto;
		if (kind == AttackSound.Auto)
			return unit != null && unit.Ranged ? AttackSound.Bow : AttackSound.Blade;
		return kind;
	}

	public static BodySound BodyOf(Combatant unit)
	{
		var kind = unit?.Template?.BodySound ?? BodySound.Auto;
		return kind == BodySound.Auto ? BodySound.Flesh : kind;
	}

	private static string Lower(object kind) => kind.ToString().ToLowerInvariant();

	// The swing of a melee strike, or the release of a shot/bolt/spell
	public static void Attack(Combatant attacker, CombatAbility ability, bool melee)
	{
		if (ability != null && !string.IsNullOrEmpty(ability.CastSound))
			Sfx.Play(ability.CastSound);
		else if (ability != null && CastKey(ability) is string cast)
			Sfx.Play(cast);
		else
		{
			var kind = AttackOf(attacker);
			if (melee || kind is not (AttackSound.Bow or AttackSound.Crossbow or AttackSound.Spell))
				Sfx.Play("swing_" + Lower(MeleeKind(kind)), -2f);
			else
				Sfx.Play(kind == AttackSound.Spell ? Sfx.SpellCast : "shot_" + Lower(kind));
		}
		Sfx.Play(attacker?.Template?.AttackVoice, -3f);
	}

	// The blow, arrow or spell landing on its target, with what it caused
	public static void Impact(HitEvent hit)
	{
		if (hit.ManaStolen > 0)
			Sfx.Play(Sfx.SpellHit);
		else if (hit.ShieldBlocked)
			Sfx.Play(Sfx.ShieldBlock);
		else if (hit.Dodged)
			Sfx.Play(Sfx.Dodge);
		else if (hit.Damage == 0 && hit.Ability?.Kind != CombatAbilityKind.PoisonSpit)
			Sfx.Play(Sfx.Block);
		else
		{
			Sfx.Play(ImpactKey(hit));
			if (hit.Critical)
				Sfx.Play(Sfx.Critical);
			if (!hit.Killed && GD.Randf() < 0.6f)
				Sfx.Play(hit.Target?.Template?.HurtVoice, -4f);
		}
		if (hit.Stunned)
			Sfx.PlayLater(Sfx.Stun, 0.15);
		if (hit.Frozen || hit.AttackerFrozen)
			Sfx.PlayLater(Sfx.Freeze, 0.1);
		if (hit.Bleeding)
			Sfx.PlayLater(hit.Target.Poisoned ? Sfx.Poison : Sfx.Bleed, 0.15);
		if (hit.Killed)
			Death(hit.Target, 0.12);
	}

	public static void Death(Combatant unit, double delay = 0)
	{
		Sfx.PlayLater("death_" + Lower(BodyOf(unit)), delay);
		var voice = unit?.Template?.DeathVoice;
		if (voice != null)
			Sfx.Play(voice, -2f);
	}

	// Roar, Fortify, Curse, heals and the other abilities that hit no one
	public static void Effect(CombatAbility ability)
	{
		if (ability == null)
			return;
		Sfx.Play(!string.IsNullOrEmpty(ability.CastSound) ? ability.CastSound : CastKey(ability) ?? Sfx.Buff);
	}

	// Ranged attacks fly; melee kinds keep their own swing, the rest swing like a blade
	private static AttackSound MeleeKind(AttackSound kind) => kind switch
	{
		AttackSound.Heavy or AttackSound.Claw or AttackSound.Bite => kind,
		_ => AttackSound.Blade,
	};

	private static string CastKey(CombatAbility ability) => ability.Kind switch
	{
		CombatAbilityKind.Firebolt or CombatAbilityKind.Fireball => Sfx.FireCast,
		CombatAbilityKind.Blizzard => Sfx.FrostCast,
		CombatAbilityKind.ManaSteal => Sfx.SpellCast,
		CombatAbilityKind.PoisonSpit => Sfx.Spit,
		CombatAbilityKind.Roar or CombatAbilityKind.Taunt => Sfx.WarCry,
		CombatAbilityKind.Fortify or CombatAbilityKind.ShellGuard => Sfx.Buff,
		CombatAbilityKind.Curse or CombatAbilityKind.CurseAll => Sfx.Curse,
		CombatAbilityKind.Heal or CombatAbilityKind.HealAll or CombatAbilityKind.Rejuvenation => Sfx.Heal,
		CombatAbilityKind.Roots => Sfx.Roots,
		CombatAbilityKind.SummonEgg => Sfx.Summon,
		CombatAbilityKind.Volley => "shot_bow",
		_ => null, // weapon hits (Aimed Shot, Freeze, Bleed, Cleave...) use the unit's own attack sound
	};

	private static string ImpactKey(HitEvent hit)
	{
		var ability = hit.Ability;
		if (ability != null && !string.IsNullOrEmpty(ability.ImpactSound))
			return ability.ImpactSound;
		switch (ability?.Kind)
		{
			case CombatAbilityKind.Firebolt:
			case CombatAbilityKind.Fireball:
				return Sfx.FireHit;
			case CombatAbilityKind.Blizzard:
				return Sfx.FrostHit;
			case CombatAbilityKind.PoisonSpit:
				return Sfx.Poison;
		}
		var kind = AttackOf(hit.Actor);
		return kind switch
		{
			AttackSound.Bow or AttackSound.Crossbow => "hit_arrow",
			AttackSound.Spell => Sfx.SpellHit,
			_ => "hit_" + Lower(MeleeKind(kind)),
		};
	}
}
