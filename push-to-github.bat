@echo off
chcp 65001 >nul
rem 把本文件夹推送到私有仓库 https://github.com/ManYong4527/BG3Trainer
rem 编译产物和物品表由 .gitignore 排除，不会上传
cd /d "%~dp0"
where git >nul 2>nul || (echo 没找到 git，请先安装 Git for Windows：https://git-scm.com/download/win & pause & exit /b 1)

if not exist .git (
  git init
  git symbolic-ref HEAD refs/heads/main
)
rem 只在本仓库里补上提交者信息（如果你全局没设置过），用 GitHub 的隐私邮箱
git config user.name  >nul 2>nul || git config user.name  "ManYong4527"
git config user.email >nul 2>nul || git config user.email "ManYong4527@users.noreply.github.com"

git add -A
git commit -m "BG3Trainer: 独立修改器 GUI、收藏、手动添加物品、深色模式" || echo （没有新的改动需要提交）

git remote get-url origin >nul 2>nul || git remote add origin https://github.com/ManYong4527/BG3Trainer.git
echo.
echo 正在推送（第一次会弹出 GitHub 登录窗口）…
git push -u origin main
if %errorlevel%==0 (echo. & echo 完成：https://github.com/ManYong4527/BG3Trainer) else (echo. & echo 推送失败，请把上面的输出发给 Claude)
pause
