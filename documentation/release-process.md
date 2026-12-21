# Release Process

## Prepare the release branch

1. Update the [internal pipeline](https://dev.azure.com/dnceng/internal/_build?definitionId=954) variables to prevent consumption of nightly builds into dotnet-docker. Update `AutoUpdateDockerBranches` variable on the pipeline itself, not just on a new build, to the list of branch references (e.g. `refs/heads/main`) that you want to automatically update dotnet/dotnet-docker when scheduled builds are run; likely want to clear the variable when preparing for release.
1. Merge from the `main` branch to the appropriate release branch (e.g. `release/10.0`). Note that for patch releases, fixes should be made directly to the appropriate release branch and we do not merge from the `main` branch. Alternatively, you can create a new release branch for the minor version. See [additional branch steps](#additional-steps-when-creating-a-new-release-branch) below.
1. Review and merge in any outstanding dependabot PRs for the release branch.
1. Run the [Update release version](https://github.com/dotnet/dotnet-monitor/actions/workflows/update-release-version.yml) workflow, setting `Use workflow from` to the release branch and correctly setting the `Release type` and `Release version` options. (*NOTE:* Release version should include only major.minor.patch, without any extra labels). Review and merge in the PR created by this workflow.
1. If you merged from `main` in step 1, repeat the above step for the `main` branch with the appropriate `Release type` and `Release version`.
1. Ensure dependencies are updated appropriately e.g. the corresponding .NET versions are flowed into the release branch. See [Updating dependencies](#updating-dependencies).
1. Complete at least one successful [release build](#build-release-branch).

## (Advanced) Additional steps when creating a new release branch

1. When creating a new release branch (such as `release/10.0`) there are additional steps that need to be taken.
1. Follow [these steps](https://github.com/dotnet/arcade/blob/main/Documentation/Darc.md#setting-up-your-darc-client) to install darc.
1. Be sure to call [darc authenticate](https://github.com/dotnet/arcade/blob/main/Documentation/Darc.md#authenticate). You will need to create the requested tokens.
1. You will need to add the branch to a channel. E.g.
`darc add-default-channel --channel ".NET Core Tooling Release" --branch release/10.0 --repo https://github.com/dotnet/dotnet-monitor`
1. Ensure that `UseMicrosoftDiagnosticsMonitoringShippedVersion` is set appropriately. See [Updating dependencies](#updating-dependencies).
1. Ensure that dependabot configuration is updated at [../.github/dependabot.template.yml](../.github/dependabot.template.yml).

- It can be helpful to create test release branches (e.g. release/test/10.0). Note these branches will trigger warnings because they are considered unprotected release branches and should be deleted as soon as possible.
- If you created a build from a newly created release branch without a channel, you will get the message 'target build already exists on all channels'. To use this build you need to add it to a channel: `darc add-build-to-channel --id <Build BAR ID> --channel "General Testing"`.


## (Advanced) Additional steps for GA releases

1. [global.json](../global.json) typically points to `MicrosoftNETCoreApp100Version` and similar, but this will not work for GA releases (since the stable version has not yet been released). 
1. Change `MicrosoftNETCoreApp100Version` to `VSRedistCommonNetCoreSharedFrameworkx64100Version`
1. Change `MicrosoftAspNetCoreApp100Version` `VSRedistCommonAspNetCoreSharedFrameworkx64100Version`
1. After the release is finished, this change should be reverted.

## Updating dependencies

If necessary, update dependencies in the release branch.
> [!NOTE]
> This is typically not needed for the diagnostics packages. They are kept up-to-date by dependabot if `UseMicrosoftDiagnosticsMonitoringShippedVersion` in [../eng/Versions.props](../eng/Versions.props) is set to `true`. It might be set to `false` if feature development requiring unreleased diagnostics libraries was merged into the branch. Official releases should use the released diagnostics libraries per agreed upon policy.

1. For new branches only, you need to setup a subscription using darc: `darc add-subscription --channel ".NET Core Tooling Release" --source-repo https://github.com/dotnet/diagnostics --target-repo https://github.com/dotnet/dotnet-monitor --target-branch release/10.0 --update-frequency None --standard-automerge`
1. Note this is now a PR that needs approval rather than an immediate update.
1. Use `darc get-subscriptions --target-repo monitor` to see existing subscriptions.
1. Use `darc trigger-subscriptions` to trigger an update. This will create a pull request that will update the Versions.details.xml file.

1. In some situations the build from the subscription may not be the one you want. You can manually update dependencies using `darc update-dependencies`.
```
darc get-latest-build --channel ".NET 10 Eng" --repo arcade
darc update-dependencies --id 345433
```

**For internal/release/\* build**: You will likely need to update the existing subscription to the **internal** sdk release.

## Build Release Branch

> [!NOTE]
> Because dotnet-docker now builds images ahead of the release date, you will likely be shipping out of the `internal/release` branches even for public releases. Note that code from `release/*` is automatically mirrored to `internal/release/*` branches.

The official build will not automatically trigger for release branches. Each time a new build is needed, the pipeline will need to be invoked manually.

1. Wait for changes to be mirrored from [GitHub repository](https://github.com/dotnet/dotnet-monitor) to the [internal repository](https://dev.azure.com/dnceng/internal/_git/dotnet-dotnet-monitor).
1. Invoke the [internal pipeline](https://dev.azure.com/dnceng/internal/_build?definitionId=954) for the release branch. 

Setting `Update dotnet-docker?` parameter is set to true will update the nightly build for docker.

> [!NOTE]
> If the release is part of security servicing, build the `internal/release/*` branch instead of the `release/*` branch and set `Update dotnet-docker?` parameter to false. Ensure that all public changes have been mirrored into the release branch before starting the build.

The nightly image is `mcr.microsoft.com/dotnet/nightly/monitor`. The tag list is https://mcr.microsoft.com/v2/dotnet/nightly/monitor/tags/list.

## Release Docker Images files

1. Give the .NET Containers team the final build from the internal pipeline and confirm that their release PR includes it, as in the [October 2026 release](https://github.com/dotnet/dotnet-docker/pull/7413).
1. Coordinate approval and publishing with the .NET Containers team. Give them the all-clear before they publish the images.

The release image is `mcr.microsoft.com/dotnet/monitor`. The tag list is https://mcr.microsoft.com/v2/dotnet/monitor/tags/list.

## Release to nuget.org and Add GitHub Release

1. Run the [Generate release notes](https://github.com/dotnet/dotnet-monitor/actions/workflows/generate-release-notes.yml) workflow, setting `Use workflow from` to the release branch. Review and merge in the PR created by this workflow.
1. **The day of the release** run the [dotnet-dotnet-monitor-publish](https://dev.azure.com/dnceng/internal/_build?definitionId=1444) pipeline. During creation of the release you must select the dotnet-monitor build to release from the list of available builds.
1. The release will start the stage "Pre-Release Verification"; this will check that the above steps were done as expected. The name of the release will be updated automatically.
1. Have the release approved by another team member.
> [!NOTE]
> Please note that approval will immediately start the next phase of the workflow; there is no delay until the next day.

The remainder of the release will automatically push NuGet packages to nuget.org, [tag](https://github.com/dotnet/dotnet-monitor/tags) the commit from the build with the release version, and add a new [GitHub release](https://github.com/dotnet/dotnet-monitor/releases).

**For internal/release/\* build**: Before the `Create GitHub Release` job executes, the sources for an internal release build must be merged into the corresponding public release branch, otherwise GitHub release creation will fail (it requires the commit of the build, which would not be public). Open a PR that merges the commit chain for the release into corresponding public release branch e.g. [example PR](https://github.com/dotnet/dotnet-monitor/pull/9817) demonstrating the `internal/release/10.0 -> release/10.0` merge. Depending on when this PR is opened, its builds may fail to acquire the runtimes since the aka.ms links for them may not have been updated by the .NET release yet. Be sure to merge, not squash. (Dev opportunity: Consider automating this step before `Create GitHub Release` is executed)


## After the Release

> [!NOTE]
> Docker images are now built from internal/release branches ahead of the image publishing date. All code from release branches is automatically mirrored to internal/release branches. However, the binary contents must be sent to the public azure storage accounts **after** the release.

1. Run the [dotnet-monitor-release](https://dev.azure.com/dnceng/internal/_build?definitionId=1103) pipeline to publish the archives and checksums to the `dotnetcli` storage account. Set `Branch` to `main`, uncheck `IsDryRun` and `IsTestRun`, and select the build to publish under `Resources`.

> [!NOTE]
> Check `IsDryRun` to test storage publication without publishing the assets. Dry runs are optional and have no fixed schedule.

1. Update the `AutoUpdateDockerBranches` variable to `refs/heads/main` in the [internal pipeline](https://dev.azure.com/dnceng/internal/_build?definitionId=954) to begin the consumption of nightly builds into dotnet-docker. Note this should not necessarily be done right after the release, but after the merge from main to nightly in the dotnet-docker repo (such as https://github.com/dotnet/dotnet-docker/pull/4741). Include additional branch references and semi-colon delimit each value e.g. `refs/heads/main;refs/heads/feature/9.x`.
1. Review and merge the automatically create `Register new release information` PR.
1. For each release, push its corresponding tag to the [internal repository](https://dev.azure.com/dnceng/internal/_git/dotnet-dotnet-monitor).
1. For each release, push its corresponding tag to the `shipped/v<version>` branch in the [internal repository](https://dev.azure.com/dnceng/internal/_git/dotnet-dotnet-monitor) e.g `v8.0.0-rc.1.23458.6 -> shipped/v8.0`. If done correctly, this should be a fast-forward merge.
```sh
git remote add internal https://dev.azure.com/dnceng/internal/_git/dotnet-dotnet-monitor
git fetch --tags
git checkout v8.0.0-rc.1.23458.6
git push internal tag v8.0.0-rc.1.23458.6 # Push the tag
git push internal HEAD:shipped/v8.0 # Update the shipped branch
```
1. When necessary, update this document if its instructions were unclear or incorrect.
