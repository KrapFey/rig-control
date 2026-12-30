# Cooling

![Cooling: the curve in its editor, the cooler in 3D, and a strip for each fan below](screenshots/cooling.png)

## Curves

- **Graph:** speed by temperature. Drag a point, double-click to add one, right-click to remove it, or type the numbers under **Points**.
- **Mix:** the highest, lowest or average of other curves.
- **Flat:** one speed.
- **Shape** gives a curve a silent, balanced or performance form. **Tuning** sets how small and how short a change it ignores.

## Fans

Each fan has a strip: pick the curve it follows, or move the slider for a fixed speed. Click its name for the rest:

- name, location and airflow;
- minimum, start, stop and step limits;
- **Identify** stops the fan for 8 seconds so that you can see which it is (a pump speeds up instead);
- **Calibrate** finds where it stops and starts again, in about a minute, and sets Minimum and Start. It gives up if the CPU or graphics card passes 85 °C;
- **Swap with…** exchanges two fans' settings.

**Profiles** keep whole sets of curves and fan settings. Temperatures can be renamed under **Sensors**.

## Pumps

RigControl knows a pump by its name: the channel's own or the one you gave it has to contain "pump". Rename it if it doesn't. Then:

- its slider stops at 50 %, **Identify** speeds it up instead of stopping it, and it can't be calibrated;
- on a cooler run through liquidctl, its pump channel never gets less than 50 %, whatever you set;
- on a motherboard header there is no such floor: a curve or the pump's settings can go lower, down to a stop.

So set **Minimum** in the pump's settings to what its maker advises, and leave **Stop** at 0.

## Graphics card fans

They're always shown and stay on **Automatic**: the card decides. Switch a fan to **RigControl** to give it a curve; the first time it
says what changes and asks. The card gets its fans back when RigControl stops.

## What keeps it safe

- If the temperature a curve follows can't be read, its fans go to 100 %, as fast as their **Step up** limit lets them. A fan at a
  fixed speed stays there.
- A graphics card fan goes back to the card if the card's temperature can't be read, or if it doesn't do what it's told. While
  RigControl runs it, it gets 60 % or more from 80 °C on, whatever its curve says.
- On exit every fan goes back to the hardware's own control. NZXT controllers and liquidctl devices have none to go back to, so their
  fans are set to 60 % and their pumps to 100 %.
- After a crash RigControl starts itself again; until then fans keep their last speed. If it crashes again after three
  restarts in ten minutes, it hands every fan back instead.
- While FanControl runs, RigControl leaves the fans alone.
