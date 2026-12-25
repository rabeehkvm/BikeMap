#pragma once
#include "NavMessage.h"
#ifdef ARDUINO
#define LGFX_USE_V1
#endif
#include <LovyanGFX.hpp>

// Draws to a 240x240 sprite, so the same code also runs on a PC (see test_pc).
void drawNav(LGFX_Sprite& s, const NavMessage& m, bool stale);
void drawStatus(LGFX_Sprite& s, const char* title, const char* line1, const char* line2);
std::string distanceText(int metres);
