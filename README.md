# 🍪 [WORKS WITH v81] Cookies Scraps - Client-Side Friendly, Vanilla Friendly 🍪

---

# **WE NEED Contributors WHO'D LIKE TO DRAW MORE TEXTURES! 🎨**

Ever wanted to smack a Thumper with a giant cookie?? Now you can! 🍪

Have an idea for a sign or flashlight? Come show me in our Discord server!

[![Ko-fi](https://img.shields.io/badge/Support-0%2C%20209%2C%200?style=for-the-badge&logo=kofi&logoColor=%23fc8803&link=https%3A%2F%2Fko-fi.com%2Fccchocolatecookies)](https://ko-fi.com/ccchocolatecookies)
[<img src="https://i.imgur.com/Uv9Djbw.png" alt="Discord Server">](https://discord.gg/7r7RBpybVK)

# 📝 WHAT IT DOES

- Gives your stop signs, yield signs & flashlights a chance to spawn with a different design! 😳
- Look at your hotbar! You can tell which flashlight you picked up without switching slots. 🔦
- Using [RuntimeIcons Better Rotations](https://thunderstore.io/c/lethal-company/p/debbicar/RuntimeIcons_BetterRotations/)? Your signs & flashlights use its angles in the hotbar too! 🔦
- It's client-side! You can join anybody, even if they don't have any mods installed.
- Ordinary signs & flashlights work just like before. Sadly, you still can't eat the Cookie Sign. 😔

## ✨ IS THAT A GOLDEN SIGN??

Every Stop Sign and Yield Sign gets a **1% chance** to turn gold, even with a preset picked! Watch the edges sparkle and check your hotbar. ✨

Hosting a regular save with CookiesScraps? Golden signs sell for **5×** their usual value before the Company buying rate. One hit with either golden sign takes out enemy AI, even enemies that normally ignore damage. No extra damage to players. Everyone swings the same way, even friends without the mod! The host checks each golden hit.

## 🗿 THE MIDAS TOUCH

BONK! 🔔 Land a killing blow and watch them turn to shiny gold! The statue falls over in the exact pose you hit them in. 🏆

- Both golden signs play the Golden Frying Pan transformation sound from Valve's Team Fortress 2! 🍳 Friends with CookiesScraps hear it on the same kill. Each player controls their own volume.
- No extra damage to crewmates. The one-hit bonus is for enemies only.
- Hosting with CookiesScraps? The golden body stays full-size where it falls. Pick it up and watch it shrink into your hand! It stays small when you put it down. Your hotbar shows the statue too. 🏆
- Keep it on your ship or sell it at the Company for **$150** before the buying rate. One statue per enemy. Your crewmates still need a proper rescue! 🫡
- The host saves the pose. Friends with CookiesScraps who see the kill can match the nearby pickup to their own statue. Vanilla players and anyone who missed the kill see a regular gold bar. Match the host's **Statue value** for the same scanner estimate on new drops. Vanilla scanners can show **$0** on a fresh drop. The Company still pays the host’s price at the current buying rate.
- Under **LethalConfig → CookiesScraps → Golden signs**, turn off **Host sellable statues** to keep the big statues for the round, or change **Statue value** for future drops. No statue drops in challenge saves or on vanilla hosts.
- The bees and locusts get their own little golden swarm. 🐝
- Want some peace and quiet? Turn down **Midas impact volume** in **LethalConfig → CookiesScraps → Golden signs**. **Midas statues** toggles the visuals separately.

Open **LethalConfig → CookiesScraps → Golden signs** to change the glitter, switch off one-hit kills or adjust the sale bonus. On a vanilla host or a **weekly challenge**, gold is cosmetic. You get the usual damage & prices and no extra scrap!

---

# 👇 Currently added 👇 [1.3.14]

## 🛑 Stop Signs

- Cookie Sign 🍪 The whole thing is shaped like a pixel cookie now!
- Golden Stop Sign ✨
- Kirby Sign ⭐

## ⚠️ Yield Signs

- Starburst Sign 💥
- Yeet Sign 💨
- Golden Yield Sign ✨

## 🔦 Flashlights

- BeamLight 💡
- Sunset 🌅

## 🔋 Pro-Flashlights

- BeamLight Pro 💡
- Sunset Pro 🌅

# 🎲 Want more cookies??

Open **LethalConfig → CookiesScraps → Appearance** and try **Cookie and Sunset**! You'll get the Cookie Sign, Yeet Sign and both Sunset flashlights. Pick **Kirby and BeamLight** for the other four.

**My chances** starts at **50%** per item type. Set a slider to **100%** to always get a custom skin or **0%** to keep the original. You can also pick **All skins**, **Signs only**, **Flashlights only** or **Originals**. Switch back to **My chances** whenever you want your sliders back!

Apply a preset while you're on the ship and watch the signs, flashlights & hotbar icons change. You can toggle the icons and sign names separately.

# 👥 Playing with friends?

Match your version, skins, chances, preset and stability setting with friends. Moving items keeps their designs. A reload can assign new IDs.

Want the same design after a reload? Turn on **Stable on vanilla hosts** together. It works on modded hosts too! Signs of the same type and price will match, and so will flashlights of the same type. It's off by default for more variety!

# 📦 How to install

Install with your mod manager or merge the ZIP's `BepInEx` folder into your game folder with BepInEx 5 installed. Remove the old CookiesScraps first and keep the `scraps` folder next to the DLL. Without LethalConfig, edit `BepInEx/config/ChocolateCookies.CookiesScraps.cfg` before launching.

# 🎨 Want to add your own skins?

Put your PNG and a JSON file in the `scraps` folder. Match the original item's UV layout. Here's a stop sign you can use as a template.

```json
[
  { "type": "StopSign", "name": "My Sign", "texture": "MySign.png", "weight": 2 }
]
```

The available types are `StopSign`, `YieldSign`, `Flashlight` and `ProFlashlight`. Use a plain filename. Weight defaults to 1 and can range from 1 to 1,000. Weights only compare designs of the same type. The loader accepts up to 256 designs per type and reads files in ordinal filename order. Use the same filenames and JSON order on every modded client. Restart after changing files.

The old material field is ignored. CookiesScraps uses the original game shader and matches the stock texture name, so another mod replacing the same material may take priority.

---

## Mods:

👉 [Cookies Sounds 🎶](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesSounds/)

👉 [Cookies Presents 🎁](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesPresents/)

👉 [Cookies Scraps 🛑](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesScraps/)

## Modpacks:

👉 [Cookies Client 😊 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesClient/)

👉 [Cookies Vision 👀 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/Cookies_Vision_Modpack/)

👉 [Cookies Moons 🌑 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesMOONS/)

👉 [Cookies Server 📠 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesServer/)

👉 [Cookies VR 🥽 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesVR/)

👉 [Cookies MoreCompany 💃 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesMoreCompany/)

👉 [Cookies Schizophrenia 😨 Modpack Website](https://thunderstore.io/c/lethal-company/p/ChocolateCookies/CookiesSchizophrenia/)

## 👥 Contributors

- [@ChocolateCookies](https://github.com/direpromise)

## 💬 Support or Contact

For inquiries, suggestions, or assistance, please refer to the [mod repository](https://github.com/direpromise/CookiesScraps) or [Our Discord Server](https://discord.gg/7r7RBpybVK).
