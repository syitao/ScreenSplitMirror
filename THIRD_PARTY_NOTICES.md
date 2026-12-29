# Third-party notices

ScreenSplitMirror redistributes the following unmodified third-party components. Their licenses permit redistribution; copyright and permission notices are included here and in every release package.

| Component | Version | Use | License | Source |
| --- | --- | --- | --- | --- |
| SharpDX | 4.2.0 | Managed Direct3D 11 / DXGI bindings copied beside the executable | MIT | <https://github.com/sharpdx/SharpDX> |
| Virtual Display Driver (MttVDD) | 25.7.23 x64 driver package | Creates the two signed indirect display devices | MIT | <https://github.com/VirtualDrivers/Virtual-Display-Driver> |
| nefcon | 1.17.40 x64 command-line installer | Installs the signed VDD INF during elevated setup | MIT | <https://github.com/nefarius/nefcon> |

License texts:

- SharpDX: [LICENSE-SharpDX.txt](LICENSE-SharpDX.txt)
- Virtual Display Driver: [LICENSE-VirtualDisplayDriver.txt](LICENSE-VirtualDisplayDriver.txt)
- nefcon: [LICENSE-nefcon.txt](LICENSE-nefcon.txt)

The VDD archive itself does not contain a separate license file, so its repository license is shipped alongside the original archive. Driver binaries are not modified. SHA-256 checks are enforced by `install.ps1` before installation.

Windows, Microsoft Edge, AweSun/向日葵 and other application names are trademarks of their respective owners. ScreenSplitMirror is not affiliated with those vendors.
