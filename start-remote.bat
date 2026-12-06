@echo off
chcp 65001 > nul
title 삼성 오디세이 G50D 아이폰 무선 리모컨 서버
cls
echo ========================================================
echo    삼성 오디세이 G50D 무선 리모컨 서버
echo ========================================================
echo.
echo [1] PC 브라우저 접속 주소:
echo     http://localhost:3000
echo.
echo [2] 아이폰(Safari) 접속 주소 (동일 Wi-Fi 연결):
echo     아래 서버 로그의 "iPhone URL" 주소를 사용하세요.
echo     처음 접속하면 아래 "PIN" 6자리를 입력하세요.
echo.
echo * 팁: 아이폰 Safari에서 접속 후 [공유] -> [홈 화면에 추가]를
echo   누르면 진짜 리모컨 앱처럼 주소창 없이 전체화면으로 쓸 수 있습니다!
echo ========================================================
echo.
echo 서버 실행 중... (종료하려면 이 창을 닫으세요)
echo.

node "%~dp0server\server.js"
pause

