# Version

`Version.targets` gives each Qt extension of this repository its version:
Major.Minor.Patch from the `QtProductVersion` in the `version.props` of the extension, and a
build number as fourth part. The build number counts the commits since the last change of that
`version.props` that touch the paths of the extension (`QtVersionPaths`, e.g. `QtBridge;Shared`).

- The commit that changes `QtProductVersion` builds as `<version>.0`; every later commit of the
  extension raises the build number, so Visual Studio takes each build as an update.
- `version.props` holds nothing else, so that only a version change resets the count.
- `-p:QtProductBuild=<n>` sets the build number; without Git it is 0.
- A release is the commit that changes `QtProductVersion`. Tags mark releases; the build does
  not read them.
