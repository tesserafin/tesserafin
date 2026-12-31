# Home Assistant

Tesserafin tells Home Assistant when somebody starts, pauses, resumes or stops a film, so that the lights
can follow. Nothing has to be installed.

1. In Home Assistant, open **Settings → Automations & scenes → Create automation**, choose **Edit in
   YAML**, and paste this. Replace the two lines that say so:

   ```yaml
   alias: Lights follow the film
   triggers:
     - trigger: webhook
       webhook_id: tesserafin-CHANGE-THIS  # Long and hard to guess: whoever knows it can start the automation.
       allowed_methods: [POST]
       local_only: true
   mode: queued
   variables:
     light: light.living_room  # Your light.
   actions:
     - choose:
         - conditions: "{{ trigger.json.type in ['playback.started', 'playback.resumed'] }}"
           sequence:
             - action: light.turn_off
               target: { entity_id: "{{ light }}" }
         - conditions: "{{ trigger.json.type in ['playback.paused', 'playback.stopped'] }}"
           sequence:
             - action: light.turn_on
               target: { entity_id: "{{ light }}" }
   ```

2. In the dashboard of Tesserafin, open **Webhooks**, add one, and give it the address of Home Assistant
   as the server reaches it, then `/api/webhook/` and the `webhook_id`, as in
   `http://192.168.1.20:8123/api/webhook/tesserafin-CHANGE-THIS`. Prefer the number to
   `homeassistant.local`: a container does not find such names.
3. **Try it.** The page says whether Home Assistant answered. It answers 200 to a wrong `webhook_id` too:
   if the light does not follow, compare the two.

## One room only

A film on the television of the bedroom should leave the living room alone. Add the name of the player,
as **Devices** shows it in the dashboard, before `actions`:

```yaml
conditions: "{{ trigger.json.data.get('device', {}).get('name') == 'Living room TV' }}"
```

## New films and episodes

`library.added` comes once the server has found the names, with all that was added in one message:

```yaml
alias: Tell what is new
triggers:
  - trigger: webhook
    webhook_id: tesserafin-CHANGE-THIS-TOO
    allowed_methods: [POST]
    local_only: true
conditions: "{{ trigger.json.type == 'library.added' }}"
actions:
  - action: persistent_notification.create  # Or notify.mobile_app_… for your telephone.
    data:
      message: "New: {{ trigger.json.data['items'] | map(attribute='name') | join(', ') }}"
```

What each message holds is in [Webhooks](webhooks.md).
