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
- It's client-side! You can join anybody, even if they don't have any mods installed.
- Same damage, same prices, same batteries. Sadly, you still can't eat the Cookie Sign. 😔

---

# 👇 Currently added 👇 [1.3.3]

## 🛑 Stop Signs

- Cookie Sign 🍪 Now with a pixel art cookie on the sign and in your hotbar!
- Kirby Sign ⭐

## ⚠️ Yield Signs

- Starburst Sign 💥
- Yeet Sign 💨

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

Use the same version, skins, chances & preset to see the same designs. If the host has CookiesScraps, each item remembers its own skin when you move it, stack it or reload the save.

On a vanilla host, turn on **Stable on vanilla hosts** together if you want the designs to stick after moving things. Signs of the same type and price will match, and so will flashlights of the same type. Mixed stacks can still swap designs when reloaded. It's off by default for more variety!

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
