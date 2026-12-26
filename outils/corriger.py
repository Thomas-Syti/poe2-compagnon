# Corrections du Compagnon aux formules de Path of Building. Usage : python corriger.py <dossier du moteur>
import sys
CORRECTIONS = [
    # Une pièce peut porter deux lignes pour le même pouvoir (« Level 18 X » et « X ») : on garde le meilleur niveau.
    ("Classes/Item.lua", '''	--Sekhema's Resolve
	if baseList:Flag(nil, "JewelSocketRestriction") then''', '''	do -- Compagnon
		local seen, kept = { }, { }
		for _, skill in ipairs(self.grantedSkills) do
			local other = seen[skill.skillId]
			if other and not skill.triggered and not other.triggered then
				other.level = math.max(other.level or 1, skill.level or 1)
			else
				seen[skill.skillId] = skill
				t_insert(kept, skill)
			end
		end
		self.grantedSkills = kept
	end
	--Sekhema's Resolve
	if baseList:Flag(nil, "JewelSocketRestriction") then'''),
    # Attributs insuffisants : le jeu baisse le niveau du pouvoir, quelle que soit la pièce (vérifié sur une ceinture).
    ("Modules/CalcSetup.lua", "sourceGem.gemData and group.usingSkillSet == env.weaponSet then",
     "sourceGem.gemData and (group.usingSkillSet == env.weaponSet or group.slot and not group.slot:match(\"^Weapon\")) then -- Compagnon"),
    # Chiffres au repos, comme la feuille de personnage du jeu : sans le bonus de combat de Refraction.
    ("Modules/CalcDefence.lua", """		output.DeflectChance = calcs.deflectChance(output.DeflectionRating, enemyAccuracy)
""", """		do -- Compagnon
			local function rest(name)
				local sum = 0
				for _, value in ipairs(modDB:Tabulate("BASE", nil, name)) do
					if not (value.mod.source or ""):match("Refraction") then
						sum = sum + value.value
					end
				end
				return sum
			end
			output.RestDeflectionRating = rest("DeflectionRating") + (output.Evasion * rest("EvasionGainAsDeflection") / 100 + output.Armour * rest("ArmourGainAsDeflection") / 100) * calcLib.mod(modDB, nil, "DeflectionRating")
			output.RestDeflectChance = calcs.deflectChance(output.RestDeflectionRating, enemyAccuracy)
			output.RestElementalArmour = output.Armour * m_min(rest("ArmourAppliesToFireDamageTaken"), rest("ArmourAppliesToColdDamageTaken"), rest("ArmourAppliesToLightningDamageTaken")) / 100 + output.Armour * rest("ArmourAppliesToElementalDamageTaken") / 100
			output.RestChaosArmour = output.Armour * rest("ArmourAppliesToChaosDamageTaken") / 100
			-- Same estimate as the game's character sheet: a monster hit of the enemy level, x4 elemental, x2 chaos.
			local hit = data.monsterDamageTable[env.enemyLevel]
			output.SheetPhysicalReduction = calcs.armourReduction(output.Armour, hit)
			output.SheetElementalReduction = calcs.armourReduction(output.RestElementalArmour, hit * 4)
			output.SheetChaosReduction = calcs.armourReduction(output.RestChaosArmour, hit * 2)
		end
		output.DeflectChance = calcs.deflectChance(output.DeflectionRating, enemyAccuracy)
"""),
    # Une connexion ratée ou abandonnée n'efface plus la connexion en cours.
    ("Classes/PoEAPI.lua", """					ConPrintf("Failed to get code from server: %s", errMsg)
					self:ResetDetails()
""", """					ConPrintf("Failed to get code from server: %s", errMsg)
					-- Compagnon : la connexion en cours est gardée
"""),
    ("Classes/PoEAPI.lua", """					ConPrintf("OAuth state mismatch during authentication")
					self.authToken = nil
					self.refreshToken = nil
					self.tokenExpiry = nil
""", """					ConPrintf("OAuth state mismatch during authentication")
					-- Compagnon : la connexion en cours est gardée, la réponse douteuse est ignorée
"""),
    # Cinq minutes pour accepter la page de connexion, au lieu d'une.
    ("LaunchServer.lua", "local stopAt = os.time() + 60", "local stopAt = os.time() + 300 -- Compagnon"),
    # Annonces rendues telles quelles (« raw »), pour les objets que les formules ne connaissent pas : tablettes...
    ("Modules/McpTools/Trade.lua", """searchInput.limit = T.PageArgs(""", """searchInput.raw = { type = "boolean", description = "Return the listings as they are, in the site's order, without measuring them (for items Path of Building does not know, such as tablets)." } -- Compagnon
searchInput.limit = T.PageArgs("""),
    ("Modules/McpTools/Trade.lua", """			local safe = tradeQuery:FilterToSafeItems(fetched, search.slot.slotName)
			if search.kind""", """			local safe = args.raw and fetched or tradeQuery:FilterToSafeItems(fetched, search.slot.slotName)
			if search.kind"""),
    ("Modules/McpTools/Trade.lua", """		while measured < #listings and GetTime()""", """		if args.raw then
			measured = #listings
		end
		while measured < #listings and GetTime()"""),
    ("Modules/McpTools/Trade.lua", """		sortListings(standIn, search)
		T.Settle""", """		if args.raw then
			local order = { }
			for index in ipairs(listings) do
				order[index] = { index = index }
			end
			standIn.sortedResultTbl[1] = order
			search.raw = true
		else
			sortListings(standIn, search)
		end
		T.Settle"""),
    ("Modules/McpTools/Trade.lua", "link = not listing.whisper and listingLink(", "link = not search.raw and not listing.whisper and listingLink("),
    # Certains objets (clés d'épreuves) n'ont pas de rareté : la lecture échouait.
    ("Classes/TradeQueryRequests.lua", 't_insert(rawLines, "Rarity: " .. item.rarity)', 't_insert(rawLines, "Rarity: " .. (item.rarity or "Normal")) -- Compagnon'),
    # Les chiffres d'une waystone (Pack Size, Monster Effectiveness...) ne sont pas des lignes : on les ajoute.
    ("Classes/TradeQueryRequests.lua", '''				t_insert(rawLines, item.typeLine)

				if charmSlots then''', '''				t_insert(rawLines, item.typeLine)
				if (item.typeLine or ""):find("Waystone") then -- Compagnon
					for _, property in ipairs(item.properties or {}) do
						if property.values and property.values[1] then
							t_insert(rawLines, escapeGGGString(property.name) .. ": " .. tostring(property.values[1][1]))
						end
					end
				end

				if charmSlots then'''),
]
for fichier, avant, apres in CORRECTIONS:
    chemin = sys.argv[1] + "/" + fichier
    t = open(chemin, encoding="utf8", newline="").read()
    crlf = "\r\n" in t
    t = t.replace("\r\n", "\n")
    if apres in t:
        print(fichier, "déjà corrigé"); continue
    if t.count(avant) != 1: sys.exit(fichier + " : passage introuvable, rien changé")
    t = t.replace(avant, apres)
    open(chemin, "w", encoding="utf8", newline="").write(t.replace("\n", "\r\n") if crlf else t)
    print(fichier, "corrigé")
