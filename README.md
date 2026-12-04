# BuildAnywhere

BuildAnywhere — SMAPI-мод для Stardew Valley 1.6.15.x. Предназначен для Android ARM64 с SMAPI Android 4.3.2.5.

## Настройки config.json

- `AllowBuildingAnywhere` — включает штатную систему строительства Stardew Valley 1.6 во всех открытых локациях через `CanBuildHere` и `LooserBuildRestrictions`; карта и ограничения коллизий остаются под контролем игры.
- `AllowTillingAnywhere` — разрешить вспашку свободных проходимых тайлов на улице.
- `AllowPlantingAnywhere` — разрешить посадку семян и саженцев в других локациях с сохранением предметных правил посадки.
- `AllowCropsOutsideSeason` — разрешить рост культур вне обычного сезона.
- `PreserveTilledSoilOutsideFarm` — не удалять вспаханную землю в наружных локациях.
- `AllowOutdoorFurniture` — разрешить размещение мебели снаружи.
- `AllowBedsAndFridgesOutdoors` — разрешить кровати и стандартный мини-холодильник снаружи.
- `InfinitePlayerTentUse` — не расходовать набор палатки при успешной установке.
- `AllowSleepingInLinusTent` — добавить взаимодействие для сна внутри палатки Линуса.
- `AllowSpawningInLinusTent` — использовать палатку Линуса как место пробуждения после потери сознания и боевого нокаута в Долине.

Полив, удобрения, ежедневный рост и сбор урожая используют стандартные игровые механики HoeDirt/Crop; мод сохраняет почву и включает сезонный режим отдельной настройкой.

## Сборка

GitHub Actions собирает DLL против публичных reference assemblies Stardew Valley 1.6.15 / SMAPI 4.4.0. Игровые DLL не хранятся в репозитории и не попадают в архив мода.