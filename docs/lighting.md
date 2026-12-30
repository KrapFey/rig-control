# Lighting

![Lighting: the devices on the left, the PC with its lights live, and the synced effect below](screenshots/lighting.png)

## Effects

- **Synced effect:** rainbow wave, colour cycle, breathing, static colours or a gradient, in step on every device.
- **Temperature:** the colour follows a sensor.
- **Audio:** a level meter, a spectrum or a beat pulse from what the PC plays or a microphone. Only loudness and pitch are measured;
  nothing is recorded or sent, and it listens only while such an effect is on.

## One device, one fan, one LED

- Choose a device in the list, or click its light on the PC.
- A device keeps the synced effect, gets its own, uses one that is built into it, or stays off.
- A zone can have its own colour, or a colour for each LED: paint them with the brush.
- On controllers that report their fans, each fan can play the whole effect by itself.
- **Where it is** tells RigControl which part of the PC a light is on.
- **Identify** pulses a device so that you can find it.

## Setting up

- **ARGB headers:** the board can't tell how many LEDs are connected. Enter the number once.
- **Philips Hue:** Lighting → Philips Hue… pairs a bridge. Its lamps follow about twice a second.
- **Profiles** keep whole lighting setups.

RigControl brings its own OpenRGB, without a window, and steps aside while another OpenRGB runs.
