# Dishonored Archipelago client

An [Archipelago](https://archipelago.gg) client for Dishonored (2012), Steam build 8335061. It runs outside the game,
connects to the multiworld server and uses [DHLib](https://github.com/Mkeefeus/DHLib) to read and change the game.

The matching world is [dishonored-apworld](https://github.com/Mkeefeus/dishonored-apworld).

**Status:** early development. It is not playable yet.

## Getting the source

DHLib is a git submodule, so clone with it:

```bash
git clone --recurse-submodules https://github.com/Mkeefeus/dishonored-apclient.git
```

In an existing clone:

```bash
git submodule update --init
```

## Layout

| Folder | Contents |
|---|---|
| `DHLib/` | The modding library (submodule). See its README to build the native bridge |
| `contract/` | Item and location tables shared with the apworld, and the slot data schema. Generated: do not edit |

## License

[MIT](LICENSE).

This project is not affiliated with or endorsed by Arkane Studios or Bethesda Softworks. Dishonored is a trademark of
its owners. You need your own copy of the game, and no game files are included here.
