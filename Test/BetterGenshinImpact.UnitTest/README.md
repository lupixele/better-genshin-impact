## Preparation before using unit testing

### Prepare Assets

Below the Assets directory is a submodule (submodule)
In order to prevent users who do not pay attention to the test from downloading unnecessary data, the submodule is not kept up to date, so for testing, the latest data resources in the Assets directory must be manually downloaded:
`git submodule update --remote`  
You may need to init first:
`git submodule init`

The submodule is defined in the [.gitmodules](../../.gitmodules) file, so the above git command should also be executed in the directory where the file is located.

Assets project address:[https://github.com/huiyadanli/BetterGI.UnitTest.Assets](https://github.com/huiyadanli/BetterGI.UnitTest.Assets)