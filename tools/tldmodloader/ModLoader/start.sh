echo "The script you are running has basename $( basename -- "$0"; ), dirname $( dirname -- "$0"; )";
echo "The present working directory is $( pwd; )";

STEAM_COMPAT_DATA_PATH=~/.steam/steam/steamapps/compatdata/1017180/ STEAM_COMPAT_CLIENT_INSTALL_PATH=~/.steam/steam ~/.steam/steam/steamapps/common/Proton\ -\ Experimental/proton run /$( pwd; )/TLDWorkshop.exe
