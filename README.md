# Makej.ai

Manage team projects, assign work and keep meeting notes together. This English standalone edition runs locally on Jetveo. Try the included booking website project as a project owner or a team member. No cloud account, partner service or AI key is required for the demo.

## Run with Docker Compose

Install Docker with Linux containers and Compose v2. The first build needs internet access to download the SDK and dependencies. Keep port 62147 free.

```sh
git clone https://github.com/Alfaveo/Makej.git
cd Makej
docker compose up --build
```

You can also [download the ZIP](https://github.com/Alfaveo/Makej/archive/refs/heads/main.zip), extract it and run `docker compose up --build` from the directory containing `compose.yaml`.

Once the instance is running, open **[http://localhost:62147](http://localhost:62147)**. Use the same hostname when following links.

| Account | Local password | Role |
| --- | --- | --- |
| `alex@example.com` | `local-demo` | Owner and administrator |
| `sam@example.com` | `local-demo` | Team member |

These are public test accounts. Keep the demo on your own machine and use fictional information only. Compose publishes the port on loopback. Never deploy this development instance or reuse its passwords.

## Try a handoff

1. Sign in as Alex. **My day** shows **PHOTO Review room photos**, due today. Open **Projects** to find **Launch the booking page** for Example Lodge.
2. Open a private browser window as Sam. In **My day**, open **MOBILE Test booking on mobile**, due tomorrow. Add a status note and choose **Save**.
3. As Sam, open **Meetings** and choose **New meeting**. Select **Launch the booking page**, enter a name and a few lines under **Transcript or notes**, then save.
4. As Alex, open **Meetings** and read the team's notes. To try a separate project, open the [project list](http://localhost:62147/app/case-list), choose **New project**, enter a name, select **Example Lodge** and confirm **Booking website** before choosing **Create**.

The [seed](app/demo.jvinstance) builds the fictional Example Studio team, one customer, one product, one project and two tasks. Dates are relative to the first run. Outgoing mail is redirected to a local sink and no mailbox is configured.

### Stop or reset Docker

Press Ctrl+C to stop the foreground process. Use `docker compose start` to resume the same container. The database and uploaded files live in the container. **Removing or recreating it discards your changes.** For a clean demo, run `docker compose down` followed by `docker compose up --build`.

## Develop with the Jetveo CLI

Stop the Docker demo first. Install the .NET 10 SDK and the Jetveo CLI using the [Windows installer](https://sdk.jetveo.io/install.ps1) or [shell installer](https://sdk.jetveo.io/install.sh). The Docker build uses CLI 0.26.0. From the repository root run

```sh
jv sdk install 0.43.0
jv --project app validate
jv --project app dev demo.jvinstance
```

Use the same URL and accounts as above. Ctrl+C stops the process. For background use, add `--detach` and stop it with `jv --project app dev stop demo.jvinstance`. To apply a changed seed, stop the demo and run `jv --project app dev demo.jvinstance --fresh`. This deletes the local demo database and document storage before seeding again.

- [Makej.ai.jvproj](app/Makej.ai.jvproj) pins the SDK and defines navigation, claims and features.
- [Entities](app/src/entities), [commands](app/src/commands) and [custom code](app/src/customcode) define the data model and business logic. [Pages](app/src/standalonePages) and [entity views](app/src/entityPages) define the interface.
- [The initial migration](app/src/migrations/initial.jvmigration) creates a new database. Start with an empty instance. This distribution provides no upgrade path for an existing installation.

## Optional services

The demo enables planning and meetings. Saving a meeting stores its notes and any recording locally. **Process with AI** and **Transcribe the recording** require a compatible provider and model. They may send content to that provider and incur charges. Use an environment reference such as `env:MAKEJ_AI_KEY` in the model's API key field and supply the variable privately to the running process. Compose does not forward it automatically. Keep real keys, local overrides and exported data out of source control.

The standalone build omits the private FlowERP, FaktApp and Closeveo connectors. Some settings and commands for those systems remain visible. [Standalone adapters](app/src/customcode/Integrations/Standalone.cs) disable their transfers. No billing service, account provisioning service, SMTP server or AI provider is configured.

## License

The application source is licensed under the [Apache License 2.0](LICENSE). See [NOTICE](NOTICE) for third-party attribution. The Jetveo SDK, runtime and downloaded dependencies have their own licensing terms.
